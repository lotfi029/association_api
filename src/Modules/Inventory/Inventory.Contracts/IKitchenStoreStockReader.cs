namespace Inventory.Contracts;

/// <summary>KV2-K11: the Inventory side of a kitchen season close (availability moved to <c>IKitchenStockPosting</c>, KV2-K3).</summary>
public interface IKitchenStoreStockReader
{
    /// <summary>SE-A1 (N7): the Inventory side of a season close check - stock left in the kitchen's
    /// stores and open purchase orders for the kitchen.</summary>
    Task<KitchenStoreCloseState> GetCloseStateAsync(Guid kitchenId, CancellationToken ct = default);
}

public sealed record KitchenStoreStockLine(Guid WarehouseId, string WarehouseCode, Guid ProductId, string ProductNameAr, decimal Quantity);

public sealed record KitchenStoreOpenPurchaseOrder(Guid Id, string Number, string Status, Guid WarehouseId);

/// <summary>KV2-K10: a Draft or InTransit V3 document into or out of a kitchen store (named for its SE-A1 origin; the record is
/// kept so the contract shape does not change).</summary>
public sealed record KitchenStorePendingReturn(Guid Id, string Number, Guid WarehouseId);

public sealed record KitchenStoreCloseState(
    IReadOnlyList<KitchenStoreStockLine> Stock, IReadOnlyList<KitchenStoreOpenPurchaseOrder> OpenPurchaseOrders,
    IReadOnlyList<KitchenStorePendingReturn> PendingReturns);

/// <summary>KS-A2 (P14): purchase-order numbers and status for the kitchen's order DTOs.</summary>
public interface IPurchaseOrderDirectory
{
    Task<IReadOnlyList<PurchaseOrderRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>KPW: what each purchase order orders and has received per item, in stock units (line quantity × the frozen
    /// factor) - a line removed from a Draft PO is no longer on its way to the kitchen.</summary>
    Task<IReadOnlyList<PurchaseOrderItemTotal>> GetItemTotalsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>KH: the open purchase orders (<see cref="PurchaseOrderStatuses.Open"/>) of the given kitchens - into one of
    /// their stores, or raised by the kitchen (<c>SourceKitchenId</c>) - whoever made them. Null = every kitchen. Each row
    /// names its kitchen (the store's, else the source kitchen).</summary>
    Task<IReadOnlyList<KitchenOpenPurchaseOrder>> ListOpenForKitchensAsync(IReadOnlyCollection<Guid>? kitchenIds, CancellationToken ct = default);
}

public sealed record KitchenOpenPurchaseOrder(Guid KitchenId, PurchaseOrderRef Order);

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
/// <see cref="CreatedAtUtc"/> for the production request's timeline.</summary>
public sealed record PurchaseOrderRef(
    Guid Id, string Number, string Status, Guid WarehouseId, Guid? SupplierId = null, DateTime? SentAtUtc = null, DateTime? ReceivedAtUtc = null,
    DateTime? KitchenApprovedAtUtc = null, DateTime? CreatedAtUtc = null);
