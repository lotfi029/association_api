namespace Inventory.Contracts;

/// <summary>
/// KS-A2 (P5): what a kitchen's own stores can supply - Kitchen's availability check and release read
/// it through this contract only.
/// </summary>
public interface IKitchenStoreStockReader
{
    /// <summary>Per product: <see cref="KitchenStoreStockRef.InKitchenStores"/> = non-expired stock (as of
    /// <paramref name="asOf"/>) in the ACTIVE stores of the kitchen, minus the unissued remainder of that
    /// kitchen's open material requests (so stock already promised is not offered twice);
    /// <see cref="KitchenStoreStockRef.InMainInventory"/> = non-expired stock in main warehouses, for
    /// information only. A kitchen with no store is in legacy mode: <c>InKitchenStores</c> = main-inventory
    /// stock and <c>InMainInventory</c> = 0.</summary>
    Task<IReadOnlyList<KitchenStoreStockRef>> GetAsync(Guid kitchenId, IReadOnlyCollection<Guid> productIds, DateOnly asOf, CancellationToken ct = default);

    /// <summary>The kitchen's active stores, by code.</summary>
    Task<IReadOnlyList<KitchenStoreRef>> GetStoresAsync(Guid kitchenId, CancellationToken ct = default);

    /// <summary>SE-A1 (N7): the Inventory side of a season close check - stock left in the kitchen's
    /// stores and open purchase orders for the kitchen.</summary>
    Task<KitchenStoreCloseState> GetCloseStateAsync(Guid kitchenId, CancellationToken ct = default);
}

public sealed record KitchenStoreStockLine(Guid WarehouseId, string WarehouseCode, Guid ProductId, string ProductNameAr, decimal Quantity);

public sealed record KitchenStoreOpenPurchaseOrder(Guid Id, string Number, string Status, Guid WarehouseId);

/// <summary>SE-A1: <see cref="PendingReturns"/> - kitchen return receipts not yet received into a warehouse (the stock
/// has left the kitchen but not reached the store).</summary>
public sealed record KitchenStorePendingReturn(Guid Id, string Number, Guid WarehouseId);

public sealed record KitchenStoreCloseState(
    IReadOnlyList<KitchenStoreStockLine> Stock, IReadOnlyList<KitchenStoreOpenPurchaseOrder> OpenPurchaseOrders,
    IReadOnlyList<KitchenStorePendingReturn> PendingReturns);

public sealed record KitchenStoreStockRef(Guid ProductId, decimal InKitchenStores, decimal InMainInventory);

public sealed record KitchenStoreRef(Guid WarehouseId, string Code, string NameAr);

/// <summary>KS-A2 (P14): purchase-order numbers and status for the kitchen's order DTOs.</summary>
public interface IPurchaseOrderDirectory
{
    Task<IReadOnlyList<PurchaseOrderRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>SE-A2 (F3): a purchase order's lines - what was ordered and what has been received - for the
    /// kitchen's top-up request.</summary>
    Task<IReadOnlyList<PurchaseOrderLineRef>> GetLinesAsync(Guid purchaseOrderId, CancellationToken ct = default);

    /// <summary>FIX-3 (C10): the lines of several purchase orders at once (two queries), keyed by PO id.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<PurchaseOrderLineRef>>> GetLinesManyAsync(IReadOnlyCollection<Guid> purchaseOrderIds, CancellationToken ct = default);

    /// <summary>SE-A3 (R1 §8): the receipts linked to a purchase order.</summary>
    Task<IReadOnlyList<PurchaseOrderReceiptRef>> GetReceiptsAsync(Guid purchaseOrderId, CancellationToken ct = default);
}

/// <summary>KXF-4 (N3): the ONE list of open purchase-order statuses (<see cref="PurchaseOrderRef.Status"/> names) -
/// still to be received, so something is still coming. Received, ClosedShort and Cancelled are not open. Kitchen reads it
/// for readiness, Produce, plan close, the extras and the R1 money.</summary>
public static class PurchaseOrderStatuses
{
    public static readonly IReadOnlyList<string> Open = ["Draft", "Sent", "PartiallyReceived"];

    public static bool IsOpen(string status) => Open.Contains(status);
}

/// <summary>SE-A3 appended <see cref="SupplierId"/>, <see cref="SentAtUtc"/> and <see cref="ReceivedAtUtc"/> (the last
/// change once Received) for R1's purchase lead time.</summary>
public sealed record PurchaseOrderRef(
    Guid Id, string Number, string Status, Guid WarehouseId, Guid? SupplierId = null, DateTime? SentAtUtc = null, DateTime? ReceivedAtUtc = null);

/// <summary>SE-A3 appended <see cref="EstimatedUnitCost"/> (E4, set when the line was created) and
/// <see cref="ActualUnitValue"/> (the quantity-weighted unit value of the confirmed receipts that delivered it). FIX-2 (B1)
/// appended <see cref="ValuedReceivedQuantity"/>: the confirmed received quantity that carried a unit value - the only
/// quantity <see cref="ActualUnitValue"/> may multiply (variance = valued qty × (actual − estimate)).</summary>
public sealed record PurchaseOrderLineRef(
    Guid ProductId, decimal Quantity, decimal ReceivedQuantity, decimal? EstimatedUnitCost = null, decimal? ActualUnitValue = null,
    decimal ValuedReceivedQuantity = 0);
