using Inventory.Contracts;

namespace Kitchen.Application.Features.Home;

/// <summary>What the kitchen's open purchase orders wait for: one rule for the page and the notification (association_docs#301).</summary>
internal static class KitchenOrders
{
    /// <summary>A draft waits for someone to confirm it.</summary>
    public static bool ToConfirm(PurchaseOrderRef order) => order.Status == "Draft";

    /// <summary>A confirmed order waits for its goods, also after part of them came.</summary>
    public static bool ToReceive(PurchaseOrderRef order) => order.Status is "InProgress" or "PartiallyReceived";

    /// <summary>Whole days since it was made.</summary>
    public static int DaysWaiting(PurchaseOrderRef order, DateTime now) => Math.Max(0, (int)(now - (order.CreatedAtUtc ?? now)).TotalDays);

    /// <summary>A draft older than the days of the setting.</summary>
    public static bool WaitsTooLong(PurchaseOrderRef order, DateTime now, KitchenNumbers numbers) =>
        ToConfirm(order) && DaysWaiting(order, now) >= numbers.DraftOrderDays;
}
