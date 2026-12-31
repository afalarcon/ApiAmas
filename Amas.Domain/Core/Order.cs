using Amas.Domain.Common;
using Amas.Domain.Identity;

namespace Amas.Domain.Core;

public sealed class Order : AuditableEntity
{
    public Guid? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public string Status { get; set; } = "Pending";
    public decimal Total { get; set; }
    public string? Source { get; set; }
    public DateOnly? DeliveryDate { get; set; }
    public string? CustomerNameSnapshot { get; set; }
    public string? CustomerPhoneSnapshot { get; set; }
    public string? CustomerEmailSnapshot { get; set; }
    public string? Notes { get; set; }
    public Guid? AssignedUserId { get; set; }
    public User? AssignedUser { get; set; }
    public List<OrderLine> Lines { get; set; } = [];
    public List<OrderStatusHistory> History { get; set; } = [];
}
