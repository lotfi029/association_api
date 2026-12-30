using Inventory.Domain.Enums;
using Inventory.Domain.Purchasing;

namespace Inventory.Application.Features.Purchasing;

/// <summary>When the goods of an order are due (association_docs#241, #297): the one rule behind «متأخر» of the orders page
/// (<c>PurchaseOrderSummary.IsLate</c>) and the notifications of a delivery. Every caller passes the organisation's today.</summary>
internal static class OrderDelivery
{
    /// <summary>Confirmed, and not all of it has arrived: a draft is never late to its supplier.</summary>
    public static bool AwaitsReceipt(PurchaseOrderStatus status) => status is PurchaseOrderStatus.InProgress or PurchaseOrderStatus.PartiallyReceived;

    /// <summary>The day the goods are needed by has passed while they are still to come.</summary>
    public static bool IsLate(PurchaseOrderStatus status, DateOnly? neededBy, DateOnly today) => AwaitsReceipt(status) && neededBy < today;

    /// <summary>Due today, or late.</summary>
    public static IQueryable<PurchaseOrder> WhereDue(IQueryable<PurchaseOrder> orders, DateOnly today) =>
        orders.Where(p => (p.Status == PurchaseOrderStatus.InProgress || p.Status == PurchaseOrderStatus.PartiallyReceived) && p.RequestedDeliveryDate <= today);
}
