using Amas.Domain.Common;
namespace Amas.Domain.Core;
public sealed class OrderLine : AuditableEntity
{
    public Guid OrderId { get; set; }
    public Guid? InventoryItemId { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}
