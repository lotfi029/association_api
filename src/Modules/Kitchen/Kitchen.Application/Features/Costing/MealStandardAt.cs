using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Costing;

/// <summary>
/// FIX-2 (B6): a meal's standard cost per meal <b>at a production date</b> - the ONE rule R1 section 4b and the costing
/// dashboard share. The latest <c>MealStandardCosts</c> snapshot on or before the date, unless an active manual price
/// (<c>IngredientPrices</c>, global) for one of the meal's active recipe products took effect after that snapshot and on or
/// before the date - a future-dated price no snapshot was written for - then the live <see cref="MealCostCalculator"/> at
/// the date; with no snapshot at all, the live calculator too. Results are cached per (meal, date) for the request
/// (rev R9: the dashboard calls it once per produced order). FIX-3 (C10): <see cref="PrefetchAsync"/> answers many
/// (meal, date) keys in a fixed number of queries - the same rule, decided in memory, live values by date in one batch.
/// </summary>
internal sealed class MealStandardAt(KitchenDbContext db, MealCostCalculator calculator)
{
    private readonly Dictionary<(Guid MealId, DateOnly Date), (decimal? PerMeal, DateOnly? AsOf)> _cache = [];

    public async Task PrefetchAsync(IEnumerable<(Guid MealId, DateOnly Date)> keys, CancellationToken ct)
    {
        List<(Guid MealId, DateOnly Date)> wanted = [.. keys.Distinct().Where(k => !_cache.ContainsKey(k))];
        if (wanted.Count == 0)
        {
            return;
        }

        Guid[] mealIds = [.. wanted.Select(k => k.MealId).Distinct()];
        DateOnly maxDate = wanted.Max(k => k.Date);
        var snapshots = await db.MealStandardCosts.AsNoTracking()
            .Where(s => mealIds.Contains(s.MealId) && s.AsOfDate <= maxDate)
            .Select(s => new { s.MealId, s.AsOfDate, s.CreatedAtUtc, s.PerMealCost })
            .ToListAsync(ct);
        var recipe = await db.RecipeIngredients.AsNoTracking()
            .Where(i => mealIds.Contains(i.MealId) && i.IsActive)
            .Select(i => new { i.MealId, i.ProductId })
            .ToListAsync(ct);
        Guid[] productIds = [.. recipe.Select(r => r.ProductId).Distinct()];
        var prices = await db.IngredientPrices.AsNoTracking()
            .Where(p => p.IsActive && p.KitchenId == null && productIds.Contains(p.ProductId) && p.EffectiveFrom <= maxDate)
            .Select(p => new { p.ProductId, p.EffectiveFrom })
            .ToListAsync(ct);

        List<(Guid MealId, DateOnly Date)> live = [];
        foreach ((Guid mealId, DateOnly date) in wanted)
        {
            var snapshot = snapshots.Where(s => s.MealId == mealId && s.AsOfDate <= date)
                .OrderByDescending(s => s.AsOfDate).ThenByDescending(s => s.CreatedAtUtc).FirstOrDefault();
            HashSet<Guid> mealProducts = [.. recipe.Where(r => r.MealId == mealId).Select(r => r.ProductId)];
            bool moved = snapshot is not null && prices.Any(p => mealProducts.Contains(p.ProductId) && p.EffectiveFrom > snapshot.AsOfDate && p.EffectiveFrom <= date);
            if (snapshot is not null && !moved)
            {
                _cache[(mealId, date)] = (snapshot.PerMealCost, snapshot.AsOfDate);
            }
            else
            {
                live.Add((mealId, date));
            }
        }

        foreach (IGrouping<DateOnly, (Guid MealId, DateOnly Date)> byDate in live.GroupBy(k => k.Date))
        {
            Dictionary<Guid, Kitchen.Contracts.Costing.MealStandardCostResult> computed = await calculator.StandardManyAsync([.. byDate.Select(k => k.MealId)], 1, byDate.Key, ct);
            foreach ((Guid mealId, DateOnly date) in byDate)
            {
                _cache[(mealId, date)] = computed.TryGetValue(mealId, out Kitchen.Contracts.Costing.MealStandardCostResult? r) ? (r.PerMeal.Total, date) : (null, null);
            }
        }
    }

    public async Task<(decimal? PerMeal, DateOnly? AsOf)> GetAsync(Guid mealId, DateOnly date, CancellationToken ct)
    {
        if (_cache.TryGetValue((mealId, date), out (decimal?, DateOnly?) cached))
        {
            return cached;
        }

        var snapshot = await db.MealStandardCosts.AsNoTracking()
            .Where(s => s.MealId == mealId && s.AsOfDate <= date)
            .OrderByDescending(s => s.AsOfDate).ThenByDescending(s => s.CreatedAtUtc)
            .Select(s => new { s.PerMealCost, s.AsOfDate })
            .FirstOrDefaultAsync(ct);

        bool priceMovedSince = false;
        if (snapshot is not null)
        {
            IQueryable<Guid> products = db.RecipeIngredients.Where(i => i.MealId == mealId && i.IsActive).Select(i => i.ProductId);
            priceMovedSince = await db.IngredientPrices.AnyAsync(
                p => p.IsActive && p.KitchenId == null && products.Contains(p.ProductId) && p.EffectiveFrom > snapshot.AsOfDate && p.EffectiveFrom <= date, ct);
        }

        (decimal?, DateOnly?) result;
        if (snapshot is not null && !priceMovedSince)
        {
            result = (snapshot.PerMealCost, snapshot.AsOfDate);
        }
        else
        {
            result = await calculator.StandardAsync(mealId, 1, date, ct) is { } live ? (live.PerMeal.Total, date) : (null, null);
        }

        _cache[(mealId, date)] = result;
        return result;
    }
}
