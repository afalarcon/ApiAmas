using System.Security.Claims;
using Amas.Api.Contracts;
using Amas.Application.Abstractions;
using Amas.Application.Common;
using Amas.Domain.Core;
using Amas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Amas.Api.Controllers;

[ApiController]
[Authorize(Policy = "inventory.write")]
[Route("api/v1/orders")]
public sealed class OrdersController(AmasDbContext db, ICacheService cache) : ControllerBase
{
    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub") ?? "unknown";
    private static OrderDto Map(Order o) => new(o.Id, o.CustomerId, o.Source is null ? o.Customer?.FullName : o.CustomerNameSnapshot,
        o.Source is null ? o.Customer?.Phone : o.CustomerPhoneSnapshot, o.Source is null ? o.Customer?.Email : o.CustomerEmailSnapshot,
        o.Source ?? "Anterior", o.DeliveryDate, o.Notes, o.Status, o.Total, o.CreatedAt, o.UpdatedAt, o.AssignedUserId, o.AssignedUser?.FullName,
        o.Lines.Select(x => new OrderLineDto(x.Id, x.InventoryItemId, x.Description, x.Unit, x.Quantity, x.UnitPrice)).ToList(),
        o.History.OrderBy(x => x.CreatedAt).Select(x => new OrderHistoryDto(x.Status, x.Actor, x.Note, x.CreatedAt)).ToList());

    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<OrderDto>>>> List(CancellationToken ct)
    {
        var orders = await db.Orders.AsNoTracking().AsSplitQuery().Include(x => x.Customer).Include(x => x.AssignedUser).Include(x => x.Lines).Include(x => x.History)
            .OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        return Ok(ApiResponse<IReadOnlyList<OrderDto>>.Success(orders.Select(Map).ToList()));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().AsSplitQuery().Include(x => x.Customer).Include(x => x.AssignedUser)
            .Include(x => x.Lines).Include(x => x.History).SingleOrDefaultAsync(x => x.Id == id, ct);
        return order is null ? NotFound(ApiResponse.Failure("Pedido no encontrado.")) : Ok(ApiResponse<OrderDto>.Success(Map(order)));
    }

    [HttpPost]
    public async Task<IActionResult> Create(OrderCreateRequest request, CancellationToken ct) => await SaveDraft(null, request, ct);

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, OrderCreateRequest request, CancellationToken ct) => await SaveDraft(id, request, ct);

    private async Task<IActionResult> SaveDraft(Guid? existingId, OrderCreateRequest request, CancellationToken ct)
    {
        if (request.Id == Guid.Empty || request.CustomerId == Guid.Empty || request.Lines is null || request.Lines.Count is < 1 or > 100 ||
            !new[] { "Manual", "WhatsApp", "Instagram", "Telegram", "Otro" }.Contains(request.Source) ||
            request.Notes?.Length > 2000 || request.Lines.Any(x => x.Quantity <= 0 || x.Quantity > 1000000 || decimal.Round(x.Quantity, 3) != x.Quantity || x.UnitPrice < 0 || x.UnitPrice > 1000000000 || decimal.Round(x.UnitPrice, 2) != x.UnitPrice || string.IsNullOrWhiteSpace(x.Description) || x.Description.Length > 250))
            return BadRequest(ApiResponse.Failure("Revisa el cliente, origen y conceptos del pedido."));
        if (existingId.HasValue && existingId != request.Id) return BadRequest(ApiResponse.Failure("El identificador no coincide."));
        Order? existing = null;
        if (existingId.HasValue)
        {
            existing = await db.Orders.Include(x => x.AssignedUser).Include(x => x.Lines).Include(x => x.History).SingleOrDefaultAsync(x => x.Id == existingId && x.Source != null, ct);
            if (existing is null) return NotFound(ApiResponse.Failure("Pedido no encontrado."));
            if (existing.Status != "Draft") return Conflict(ApiResponse.Failure("Solo se pueden editar borradores."));
            if (existing.UpdatedAt != request.ExpectedUpdatedAt) return Conflict(ApiResponse.Failure("El pedido cambió. Actualiza antes de guardar."));
        }
        else if (await db.Orders.AnyAsync(x => x.Id == request.Id, ct))
            return Conflict(ApiResponse.Failure("El pedido ya existe. Actualiza la lista antes de volver a intentarlo."));
        var customer = await db.Customers.FindAsync([request.CustomerId], ct);
        if (customer is null) return BadRequest(ApiResponse.Failure("El cliente no existe."));
        Amas.Domain.Identity.User? assignedUser = null;
        if (request.AssignedUserId.HasValue)
        {
            assignedUser = await db.Users.SingleOrDefaultAsync(x => x.Id == request.AssignedUserId.Value, ct);
            if (assignedUser is null || (!assignedUser.IsActive && existing?.AssignedUserId != assignedUser.Id))
                return BadRequest(ApiResponse.Failure("Selecciona un responsable activo."));
        }
        var ids = request.Lines.Where(x => x.InventoryItemId.HasValue).Select(x => x.InventoryItemId!.Value).Distinct().ToArray();
        var items = await db.InventoryItems.Where(x => ids.Contains(x.Id) && x.IsActive).ToDictionaryAsync(x => x.Id, ct);
        if (items.Count != ids.Length) return BadRequest(ApiResponse.Failure("Uno de los artículos no existe o está inactivo."));
        var order = existing ?? new Order { Id = request.Id, Status = "Draft" };
        if (existing is not null) { db.OrderLines.RemoveRange(order.Lines); order.Lines.Clear(); }
        order.CustomerId = customer.Id; order.CustomerNameSnapshot = customer.FullName;
        order.CustomerPhoneSnapshot = customer.Phone; order.CustomerEmailSnapshot = customer.Email;
        order.Source = request.Source; order.DeliveryDate = request.DeliveryDate; order.Notes = request.Notes?.Trim();
        // Older clients may omit the optional field: preserve an existing assignment.
        if (assignedUser is not null) { order.AssignedUserId = assignedUser.Id; order.AssignedUser = assignedUser; }
        if (existing is not null) order.UpdatedAt = DateTimeOffset.UtcNow;
        foreach (var line in request.Lines)
        {
            var item = line.InventoryItemId.HasValue ? items[line.InventoryItemId.Value] : null;
            var newLine = new OrderLine { OrderId = order.Id, InventoryItemId = item?.Id, Description = item?.Name ?? line.Description.Trim(), Unit = item?.Unit,
                Quantity = line.Quantity, UnitPrice = line.UnitPrice };
            order.Lines.Add(newLine);
            if (existing is not null) db.OrderLines.Add(newLine);
        }
        order.Total = order.Lines.Sum(x => x.Quantity * x.UnitPrice);
        if (order.Total > 9999999999999999m) return BadRequest(ApiResponse.Failure("El total supera el límite permitido."));
        order.Total = decimal.Round(order.Total, 2, MidpointRounding.AwayFromZero);
        var draftHistory = new OrderStatusHistory { OrderId = order.Id, Status = order.Status, Actor = Actor, Note = existing is null ? null : "Borrador actualizado" };
        order.History.Add(draftHistory);
        if (existing is not null) db.OrderStatusHistory.Add(draftHistory);
        if (existing is null) db.Orders.Add(order);
        await db.SaveChangesAsync(ct);
        return existing is null
            ? Created($"/api/v1/orders/{order.Id}", ApiResponse<OrderDto>.Success(Map(order)))
            : Ok(ApiResponse<OrderDto>.Success(Map(order)));
    }

    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, OrderStatusRequest request, CancellationToken ct)
    {
        if (request.Note?.Length > 1000) return BadRequest(ApiResponse.Failure("La observación es demasiado larga."));
        var order = await db.Orders.Include(x => x.AssignedUser).Include(x => x.Lines).Include(x => x.History).SingleOrDefaultAsync(x => x.Id == id && x.Source != null, ct);
        if (order is null) return NotFound(ApiResponse.Failure("Pedido no encontrado."));
        if (request.Status == order.Status) return Ok(ApiResponse<OrderDto>.Success(Map(order)));
        if (order.UpdatedAt != request.ExpectedUpdatedAt) return Conflict(ApiResponse.Failure("El pedido cambió. Actualiza antes de continuar."));
        var allowed = order.Status switch {
            "Draft" => new[] { "Confirmed", "Cancelled" }, "Confirmed" => new[] { "InProgress", "Cancelled" },
            "InProgress" => new[] { "Ready", "Cancelled" }, "Ready" => new[] { "Delivered", "Cancelled" }, _ => Array.Empty<string>() };
        if (!allowed.Contains(request.Status)) return BadRequest(ApiResponse.Failure("El cambio de estado no está permitido."));
        if (request.Status == "Cancelled" && order.Status != "Draft" && request.RestoreStock is null)
            return BadRequest(ApiResponse.Failure("Indica explícitamente si los artículos regresan al inventario."));
        if (request.Status == "Confirmed" || (request.Status == "Cancelled" && order.Status != "Draft" && request.RestoreStock == true))
        {
            var groups = order.Lines.Where(x => x.InventoryItemId.HasValue).GroupBy(x => x.InventoryItemId!.Value)
                .Select(x => new { Id = x.Key, Quantity = x.Sum(y => y.Quantity) }).ToList();
            var ids = groups.Select(x => x.Id).ToArray();
            var items = await db.InventoryItems.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            if (items.Count != ids.Length) return Conflict(ApiResponse.Failure("Un artículo ya no está disponible."));
            foreach (var group in groups)
            {
                var item = items[group.Id];
                if (request.Status == "Confirmed" && (!item.IsActive || item.CurrentStock < group.Quantity))
                    return Conflict(ApiResponse.Failure($"Existencia insuficiente o artículo inactivo: {item.Name}."));
            }
            foreach (var group in groups)
            {
                var item = items[group.Id];
                var exit = request.Status == "Confirmed";
                item.CurrentStock += exit ? -group.Quantity : group.Quantity;
                db.InventoryMovements.Add(new InventoryMovement { InventoryItemId = item.Id, MovementType = exit ? "Exit" : "Entry",
                    Quantity = group.Quantity, StockAfter = item.CurrentStock, Reason = exit ? "Confirmación de pedido" : "Cancelación de pedido",
                    Reference = $"order:{order.Id}" });
            }
        }
        order.Status = request.Status;
        var historyNote = request.Status == "Cancelled" && request.RestoreStock.HasValue
            ? (request.RestoreStock.Value ? "Existencias reintegradas." : "Cancelado sin reintegrar existencias.") : request.Note?.Trim();
        var history = new OrderStatusHistory { OrderId = order.Id, Status = request.Status, Actor = Actor, Note = historyNote };
        order.History.Add(history);
        db.OrderStatusHistory.Add(history);
        await db.SaveChangesAsync(ct);
        await cache.RemoveAsync(CacheKeys.InventoryItems, ct);
        return Ok(ApiResponse<OrderDto>.Success(Map(order)));
    }

    [HttpPut("{id:guid}/delivery-date")]
    public async Task<IActionResult> UpdateDeliveryDate(Guid id, OrderDeliveryDateRequest request, CancellationToken ct)
    {
        var order = await db.Orders.Include(x => x.AssignedUser).Include(x => x.Lines).Include(x => x.History)
            .SingleOrDefaultAsync(x => x.Id == id && x.Source != null, ct);
        if (order is null) return NotFound(ApiResponse.Failure("Pedido no encontrado."));
        if (order.Status is "Delivered" or "Cancelled") return Conflict(ApiResponse.Failure("El pedido ya está cerrado."));
        if (order.DeliveryDate == request.DeliveryDate) return Ok(ApiResponse<OrderDto>.Success(Map(order)));
        if (order.UpdatedAt != request.ExpectedUpdatedAt) return Conflict(ApiResponse.Failure("El pedido cambió. Actualiza antes de guardar."));
        var before = order.DeliveryDate?.ToString("yyyy-MM-dd") ?? "sin fecha";
        order.DeliveryDate = request.DeliveryDate;
        var after = order.DeliveryDate?.ToString("yyyy-MM-dd") ?? "sin fecha";
        var history = new OrderStatusHistory { OrderId = order.Id, Status = order.Status, Actor = Actor,
            Note = $"Fecha de entrega: {before} → {after}." };
        order.History.Add(history); db.OrderStatusHistory.Add(history);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<OrderDto>.Success(Map(order)));
    }

    [HttpPut("{id:guid}/assignee")]
    public async Task<IActionResult> UpdateAssignee(Guid id, OrderAssigneeRequest request, CancellationToken ct)
    {
        var order = await db.Orders.Include(x => x.AssignedUser).Include(x => x.Lines).Include(x => x.History)
            .SingleOrDefaultAsync(x => x.Id == id && x.Source != null, ct);
        if (order is null) return NotFound(ApiResponse.Failure("Pedido no encontrado."));
        if (order.Status is "Delivered" or "Cancelled") return Conflict(ApiResponse.Failure("El pedido ya está cerrado."));
        if (order.AssignedUserId == request.AssignedUserId) return Ok(ApiResponse<OrderDto>.Success(Map(order)));
        if (order.UpdatedAt != request.ExpectedUpdatedAt) return Conflict(ApiResponse.Failure("El pedido cambió. Actualiza antes de guardar."));
        var assignee = request.AssignedUserId.HasValue
            ? await db.Users.SingleOrDefaultAsync(x => x.Id == request.AssignedUserId.Value && x.IsActive, ct)
            : null;
        if (request.AssignedUserId.HasValue && assignee is null) return BadRequest(ApiResponse.Failure("Selecciona un responsable activo."));
        var before = order.AssignedUser?.FullName ?? "sin asignar";
        order.AssignedUserId = assignee?.Id; order.AssignedUser = assignee;
        var history = new OrderStatusHistory { OrderId = order.Id, Status = order.Status, Actor = Actor,
            Note = $"Responsable: {before} → {assignee?.FullName ?? "sin asignar"}." };
        order.History.Add(history); db.OrderStatusHistory.Add(history);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<OrderDto>.Success(Map(order)));
    }
}
public sealed record OrderLineRequest(Guid? InventoryItemId, string Description, decimal Quantity, decimal UnitPrice);
public sealed record OrderCreateRequest(Guid Id, Guid CustomerId, string Source, DateOnly? DeliveryDate, string? Notes, List<OrderLineRequest> Lines, DateTimeOffset? ExpectedUpdatedAt = null, Guid? AssignedUserId = null);
public sealed record OrderStatusRequest(string Status, string? Note, bool? RestoreStock = null, DateTimeOffset? ExpectedUpdatedAt = null);
public sealed record OrderDeliveryDateRequest(DateOnly? DeliveryDate, DateTimeOffset? ExpectedUpdatedAt = null);
public sealed record OrderAssigneeRequest(Guid? AssignedUserId, DateTimeOffset? ExpectedUpdatedAt = null);
public sealed record OrderLineDto(Guid Id, Guid? InventoryItemId, string Description, string? Unit, decimal Quantity, decimal UnitPrice);
public sealed record OrderHistoryDto(string Status, string Actor, string? Note, DateTimeOffset CreatedAt);
public sealed record OrderDto(Guid Id, Guid? CustomerId, string? CustomerName, string? CustomerPhone, string? CustomerEmail, string? Source,
    DateOnly? DeliveryDate, string? Notes, string Status, decimal Total, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, Guid? AssignedUserId, string? AssignedUserName, List<OrderLineDto> Lines, List<OrderHistoryDto> History);
