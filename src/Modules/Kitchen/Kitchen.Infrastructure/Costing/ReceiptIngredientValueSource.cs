using Inventory.Contracts;
using Kitchen.Contracts.Costing;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Costing;

/// <summary>
/// FIX-5 (§2): today's <see cref="IIngredientValueSource"/> - receipt values. Per product: (1) the weighted average
/// <c>UnitValue</c> of the kitchen's valued lots (<c>KitchenStock</c>: quantity &gt; 0, a unit value &gt; 0, expiry null or
/// on/after <c>asOf</c>) - «فعلي»; else (2) the E4 estimate (<see cref="IUnitCostEstimator"/>: catalogue, highest listed,
/// last confirmed receipt) - «تقديري»; else (3) none - «بلا سعر». The average is unrounded.
/// <para>
/// Lives in Kitchen.Infrastructure, not Inventory (a deviation from the plan text): a lot's receipt value is carried on the
/// kitchen's own <c>kit.KitchenStock</c> row, which Inventory cannot read. Registered with <c>TryAddScoped</c> - the
/// accounting module replaces it by registering its own implementation first.
/// </para>
/// <para><b>AMS0002-exempt, per-method</b>: its only caller, the batch meal-cost calculator, reads the order through
/// <c>ApplyKitchenScope</c> before asking for that order's kitchen; this reads only that kitchen's stock. Listed in
/// CLAUDE.md.</para>
/// </summary>
internal sealed class ReceiptIngredientValueSource(KitchenDbContext db, IUnitCostEstimator estimator) : IIngredientValueSource
{
#pragma warning disable AMS0002 // the calculator scope-checked the order's kitchen first; one kitchen's lots only - see class doc comment
    public async Task<IReadOnlyDictionary<Guid, IngredientUnitValue>> GetUnitValuesAsync(
        Guid kitchenId, IReadOnlyCollection<Guid> productIds, DateOnly asOf, CancellationToken ct = default)
    {
        if (productIds.Count == 0)
        {
            return new Dictionary<Guid, IngredientUnitValue>();
        }

        Guid[] ids = [.. productIds.Distinct()];
        var lots = await db.KitchenStock.AsNoTracking()
            .Where(s => s.KitchenId == kitchenId && ids.Contains(s.ProductId) && s.Quantity > 0
                && s.UnitValue != null && s.UnitValue > 0 && (s.ExpiryDate == null || s.ExpiryDate >= asOf))
            .Select(s => new { s.ProductId, s.Quantity, UnitValue = s.UnitValue!.Value })
            .ToListAsync(ct);
        var values = lots
            .GroupBy(l => l.ProductId)
            .ToDictionary(
                g => g.Key,
                g => new IngredientUnitValue(g.Key, g.Sum(l => l.Quantity * l.UnitValue) / g.Sum(l => l.Quantity), IngredientValueSources.Actual));

        Guid[] rest = [.. ids.Where(p => !values.ContainsKey(p))];
        if (rest.Length > 0)
        {
            IReadOnlyDictionary<Guid, UnitCostEstimate> estimates = await estimator.EstimateAsync(rest, ct);
            foreach (Guid productId in rest)
            {
                decimal? estimate = estimates.GetValueOrDefault(productId)?.UnitCost;
                values[productId] = estimate is { } e
                    ? new IngredientUnitValue(productId, e, IngredientValueSources.Estimate)
                    : new IngredientUnitValue(productId, null, IngredientValueSources.None);
            }
        }

        return values;
    }
#pragma warning restore AMS0002
}
