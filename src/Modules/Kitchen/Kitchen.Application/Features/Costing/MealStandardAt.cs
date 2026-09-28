using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Costing;

/// <summary>
/// FIX-2 (B6): a meal's standard cost per meal <b>at a production date</b> - the ONE rule R1 section 4b and the costing
/// dashboard share. The latest <c>MealStandardCosts</c> snapshot on or before the date, unless an active manual price
/// (<c>IngredientPrices</c>, global) for one of the meal's active recipe products took effect after that snapshot and on or
/// before the date - a future-dated price no snapshot was written for - then the live <see cref="MealCostCalculator"/> at
/// the date; with no snapshot at all, the live calculator too. Results are cached per (meal, date) for the request
/// (rev R9: the dashboard calls it once per produced order).
/// </summary>
internal sealed class MealStandardAt(KitchenDbContext db, MealCostCalculator calculator)
{
    private readonly Dictionary<(Guid MealId, DateOnly Date), (decimal? PerMeal, DateOnly? AsOf)> _cache = [];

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
