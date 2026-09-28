namespace Kitchen.Contracts.Costing;

/// <summary>FIX-5: where an ingredient's unit value came from - «فعلي» (a receipt value), «تقديري» (an estimate) or
/// «بلا سعر» (none; counts as 0 and is flagged).</summary>
public static class IngredientValueSources
{
    public const string Actual = "Actual";
    public const string Estimate = "Estimate";
    public const string None = "None";
}

/// <summary>One product's unit value, and its source (<see cref="IngredientValueSources"/>).</summary>
public sealed record IngredientUnitValue(Guid ProductId, decimal? UnitValue, string Source);

/// <summary>
/// FIX-5 (<c>KITCHEN-MEAL-COST-PLAN.md</c> §2, "the accounting seam"): the ONE place the batch meal-cost calculator gets
/// the money value of an ingredient for an order that has not been produced yet. Today's only implementation,
/// <c>ReceiptIngredientValueSource</c> (Kitchen.Infrastructure), uses receipt values: (1) the weighted average
/// <c>UnitValue</c> of the kitchen's valued lots of the product that are still in date on <c>asOf</c>, else (2) the E4
/// estimate (<c>IUnitCostEstimator</c>), else (3) none. When the accounting module exists it registers its own
/// implementation - Kitchen registers this one with <c>TryAddScoped</c>, so an implementation registered first wins and
/// nothing else changes. It lives in Contracts so that module can implement it without referencing Kitchen.Application.
/// </summary>
public interface IIngredientValueSource
{
    /// <summary>Every requested product gets an entry (<see cref="IngredientValueSources.None"/> when there is no value).
    /// <paramref name="asOf"/> is the expiry cut-off: max(today, plan date) for a plan's order, today for a manual one.</summary>
    Task<IReadOnlyDictionary<Guid, IngredientUnitValue>> GetUnitValuesAsync(
        Guid kitchenId, IReadOnlyCollection<Guid> productIds, DateOnly asOf, CancellationToken ct = default);
}
