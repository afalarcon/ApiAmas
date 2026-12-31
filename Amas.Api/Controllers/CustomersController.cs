using Amas.Api.Contracts;
using Amas.Domain.Core;
using Amas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace Amas.Api.Controllers;

[ApiController]
[Authorize(Policy = "inventory.write")]
[Route("api/v1/customers")]
public sealed class CustomersController(AmasDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(ApiResponse<List<CustomerDto>>.Success(
        await db.Customers.AsNoTracking().OrderBy(x => x.FullName).Select(x => new CustomerDto(x.Id, x.FullName, x.Phone, x.Email)).ToListAsync(ct)));

    [HttpPost]
    public async Task<IActionResult> Create(CustomerRequest request, CancellationToken ct) => await Save(null, request, ct);
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, CustomerRequest request, CancellationToken ct) => await Save(id, request, ct);
    private async Task<IActionResult> Save(Guid? id, CustomerRequest request, CancellationToken ct)
    {
        var name = request.FullName?.Trim(); var phone = request.Phone?.Trim(); var email = request.Email?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 180 || phone?.Length > 80 || email?.Length > 180 ||
            (string.IsNullOrWhiteSpace(phone) && string.IsNullOrWhiteSpace(email)))
            return BadRequest(ApiResponse.Failure("Indica nombre y teléfono o correo válidos."));
        phone = string.IsNullOrWhiteSpace(phone) ? null : phone;
        email = string.IsNullOrWhiteSpace(email) ? null : email;
        if (email is not null && !System.Net.Mail.MailAddress.TryCreate(email, out _)) return BadRequest(ApiResponse.Failure("Correo inválido."));
        if (await db.Customers.AnyAsync(x => x.Id != id && ((phone != null && x.Phone == phone) || (email != null && x.Email != null && x.Email.ToLower() == email)), ct))
            return Conflict(ApiResponse.Failure("Ya existe un cliente con ese teléfono o correo."));
        var customer = id.HasValue ? await db.Customers.FindAsync([id.Value], ct) : new Customer();
        if (customer is null) return NotFound(ApiResponse.Failure("Cliente no encontrado."));
        customer.FullName = name; customer.Phone = phone; customer.Email = email;
        if (!id.HasValue) db.Customers.Add(customer);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<CustomerDto>.Success(new(customer.Id, customer.FullName, customer.Phone, customer.Email)));
    }
}
public sealed record CustomerRequest(string FullName, string? Phone, string? Email);
public sealed record CustomerDto(Guid Id, string FullName, string? Phone, string? Email);
