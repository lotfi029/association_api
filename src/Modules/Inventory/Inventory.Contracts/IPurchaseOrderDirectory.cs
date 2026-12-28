namespace Inventory.Contracts;

/// <summary>KS-A2 (P14): purchase-order numbers and status for the kitchen's order DTOs.</summary>
public interface IPurchaseOrderDirectory
{
    Task<IReadOnlyList<PurchaseOrderRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>KPW: what each purchase order orders and has received per item, in stock units (line quantity × the frozen
    /// factor) - a line removed from a Draft PO is no longer on its way to the kitchen.</summary>
    Task<IReadOnlyList<PurchaseOrderItemTotal>> GetItemTotalsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>KH / production without kitchens: the open purchase orders (<see cref="PurchaseOrderStatuses.Open"/>) of
    /// production - into a warehouse of «مخازن المطبخ», or raised by a production line (<c>ExternalRefType</c> starting "Kitchen") -
    /// whoever made them.</summary>
    Task<IReadOnlyList<PurchaseOrderRef>> ListOpenForKitchenAsync(CancellationToken ct = default);

    /// <summary>Is a vendor receipt or purchase return the kitchen's? True when its order was raised by production
    /// (<c>ExternalRefType</c> starting "Kitchen"), or when the order's or the document's own warehouse is a kitchen one
    /// («مخازن المطبخ», or the old kitchen store); never by its fund. An unknown order leaves the warehouse to decide.</summary>
    Task<bool> IsForKitchenAsync(Guid? purchaseOrderId, Guid warehouseId, CancellationToken ct = default);

    /// <summary>What the started purchase orders (InProgress, PartiallyReceived) into one warehouse have not received yet, per item
    /// in its stock unit, whoever made the order. Each order line counts what it still owes, never below zero; an item with
    /// nothing left to arrive is not listed. Drafts are left out: nobody has ordered them yet.</summary>
    Task<IReadOnlyList<PurchaseOrderItemOnTheWay>> ListOnTheWayAsync(Guid warehouseId, CancellationToken ct = default);
}

public sealed record PurchaseOrderItemTotal(Guid PurchaseOrderId, Guid ItemId, decimal Ordered, decimal Received);

/// <summary><see cref="Quantity"/> is above zero, in the item's stock unit.</summary>
public sealed record PurchaseOrderItemOnTheWay(Guid ItemId, decimal Quantity);

/// <summary>KXF-4 (N3): the ONE list of open purchase-order statuses (<see cref="PurchaseOrderRef.Status"/> names) -
/// still to be received, so something is still coming. Received, ClosedShort and Cancelled are not open. Kitchen reads it
/// for readiness, Produce, plan close, the extras and the R1 money.</summary>
public static class PurchaseOrderStatuses
{
    public static readonly IReadOnlyList<string> Open = ["Draft", "InProgress", "PartiallyReceived"];

    public static bool IsOpen(string status) => Open.Contains(status);
}

/// <summary>SE-A3 appended <see cref="SupplierId"/>, <see cref="SentAtUtc"/> and <see cref="ReceivedAtUtc"/> (the last
/// change once Received) for R1's purchase lead time. KD-6 appended <see cref="CreatedAtUtc"/> for the production
/// request's timeline. REVIEW-2026-12 (M3) removed the kitchen-approval and sent-for-approval fields (no reader).</summary>
public sealed record PurchaseOrderRef(
    Guid Id, string Number, string Status, Guid WarehouseId, Guid? SupplierId = null, DateTime? SentAtUtc = null, DateTime? ReceivedAtUtc = null,
    DateTime? CreatedAtUtc = null);
