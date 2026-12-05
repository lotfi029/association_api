namespace Inventory.Contracts;

/// <summary>KS-A2 (P14): purchase-order numbers and status for the kitchen's order DTOs.</summary>
public interface IPurchaseOrderDirectory
{
    Task<IReadOnlyList<PurchaseOrderRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>KPW: what each purchase order orders and has received per item, in stock units (line quantity × the frozen
    /// factor) - a line removed from a Draft PO is no longer on its way to the kitchen.</summary>
    Task<IReadOnlyList<PurchaseOrderItemTotal>> GetItemTotalsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>KH / production without kitchens: the open purchase orders (<see cref="PurchaseOrderStatuses.Open"/>) of
    /// production - into the kitchen store, or raised by a production line (<c>ExternalRefType</c> starting "Kitchen") -
    /// whoever made them.</summary>
    Task<IReadOnlyList<PurchaseOrderRef>> ListOpenForKitchenAsync(CancellationToken ct = default);
}

public sealed record PurchaseOrderItemTotal(Guid PurchaseOrderId, Guid ItemId, decimal Ordered, decimal Received);

/// <summary>KXF-4 (N3): the ONE list of open purchase-order statuses (<see cref="PurchaseOrderRef.Status"/> names) -
/// still to be received, so something is still coming. Received, ClosedShort and Cancelled are not open. Kitchen reads it
/// for readiness, Produce, plan close, the extras and the R1 money.</summary>
public static class PurchaseOrderStatuses
{
    public static readonly IReadOnlyList<string> Open = ["Draft", "KitchenApproved", "Sent", "PartiallyReceived"];

    public static bool IsOpen(string status) => Open.Contains(status);
}

/// <summary>SE-A3 appended <see cref="SupplierId"/>, <see cref="SentAtUtc"/> and <see cref="ReceivedAtUtc"/> (the last
/// change once Received) for R1's purchase lead time. KD-6 appended <see cref="KitchenApprovedAtUtc"/> and
/// <see cref="CreatedAtUtc"/> for the production request's timeline. KL-A3 appended <see cref="SentForApprovalAtUtc"/>
/// (a kitchen Draft waits for finance only once sent).</summary>
public sealed record PurchaseOrderRef(
    Guid Id, string Number, string Status, Guid WarehouseId, Guid? SupplierId = null, DateTime? SentAtUtc = null, DateTime? ReceivedAtUtc = null,
    DateTime? KitchenApprovedAtUtc = null, DateTime? CreatedAtUtc = null, DateTime? SentForApprovalAtUtc = null, bool AwaitsFinance = false);
