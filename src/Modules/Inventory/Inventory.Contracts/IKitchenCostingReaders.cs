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
