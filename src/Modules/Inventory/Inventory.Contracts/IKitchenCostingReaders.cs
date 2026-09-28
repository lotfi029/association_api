namespace Inventory.Contracts;

/// <summary>
/// SE-A3 (E4): the ONE estimate of a product's unit cost, used where no real value exists - the kitchen's
/// unvalued (donated) consumption, the money still needed for missing items, and a purchase-order line's
/// <c>EstimatedUnitCost</c>. Order: the supplier catalogue's <c>LastKnownUnitValue</c> (the preferred supplier
/// first, then any supplier with a value), else the product's last confirmed receipt unit value, else none
/// («بلا سعر»). Accounting is deferred: an estimate is information, never a journal value.
/// </summary>
public interface IUnitCostEstimator
{
    Task<IReadOnlyDictionary<Guid, UnitCostEstimate>> EstimateAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct = default);
}

/// <summary><see cref="Source"/> is <see cref="UnitCostSources.Catalogue"/>, <see cref="UnitCostSources.LastReceipt"/>
/// or <see cref="UnitCostSources.None"/> (then <see cref="UnitCost"/> is null).</summary>
public sealed record UnitCostEstimate(Guid ProductId, decimal? UnitCost, string Source);

public static class UnitCostSources
{
    public const string Catalogue = "Catalogue";
    public const string LastReceipt = "LastReceipt";
    public const string None = "None";
}

/// <summary>SE-A3 (R1 §3): batch identity for the kitchen's consumption rows - number, supplier or donor, expiry,
/// unit value.</summary>
public interface IBatchDirectory
{
    Task<IReadOnlyList<BatchRef>> GetAsync(IReadOnlyCollection<Guid> batchIds, CancellationToken ct = default);
}

public sealed record BatchRef(Guid Id, Guid ProductId, string BatchNumber, Guid? SupplierId, DateOnly? ExpiryDate, decimal? UnitValue);

/// <summary>SE-A3 (R2 inputs): a season's kitchen-store receipts and purchase orders (stamped with its
/// <c>SeasonId</c>, SE-A1 N4).</summary>
public interface ISeasonInventoryReader
{
    /// <summary>Confirmed receipts only.</summary>
    Task<IReadOnlyList<SeasonReceiptRef>> GetReceiptsAsync(Guid seasonId, CancellationToken ct = default);

    /// <summary>Every purchase order of the season except Cancelled ones.</summary>
    Task<IReadOnlyList<SeasonPurchaseOrderRef>> GetPurchaseOrdersAsync(Guid seasonId, CancellationToken ct = default);
}

public sealed record SeasonReceiptLine(Guid ProductId, decimal Quantity, decimal? UnitValue);

public sealed record SeasonReceiptRef(
    Guid Id, string Number, Guid SupplierId, DateOnly ReceiptDate, Guid? PurchaseOrderId, IReadOnlyList<SeasonReceiptLine> Lines);

public sealed record SeasonPurchaseOrderRef(Guid Id, string Number, Guid? SupplierId, string Status, IReadOnlyList<PurchaseOrderLineRef> Lines);

/// <summary>SE-A3 (R1 §8): the confirmed or draft receipts that deliver a purchase order.</summary>
public sealed record PurchaseOrderReceiptRef(Guid Id, string Number, string Status, DateOnly ReceiptDate);
