using Amas.Domain.Common;
namespace Amas.Domain.Core;
public sealed class OrderStatusHistory : AuditableEntity
{
    public Guid OrderId { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Actor { get; set; } = string.Empty;
    public string? Note { get; set; }
}
