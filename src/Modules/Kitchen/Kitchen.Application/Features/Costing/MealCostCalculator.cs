using System.Text.Json;
using Inventory.Contracts;
using Kitchen.Application.Features.Planning;
using Kitchen.Contracts.Costing;
using Kitchen.Domain.Costing;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Costing;

/// <summary>
/// MC-A1 (§3.2): the ONE meal cost calculator - the standard-cost endpoint, the costing list, the snapshot writer,
/// R1 section 4b's "vs standard", donation quotes (MC-A2) and the dashboard all call it.
/// <para>
/// <b>Price source order:</b> the manual price list (<c>IngredientPrices</c>: the active row with the latest
/// <c>EffectiveFrom</c> ≤ the date) → the E4 estimate (<see cref="IUnitCostEstimator"/>: catalogue, then last receipt -
/// reused, never copied) → none. Flags: Manual (يدوي) / Estimated (تقديري) / None (بلا سعر).
/// </para>
/// <para>
/// <b>Per meal (C6, the headline):</b> <c>qtyPerMeal = QuantityPerYield ÷ YieldServings</c>, value = qty × price;
/// <c>extrasPerMeal = Σ PerMeal extras + Σ PerBatch extras ÷ YieldServings</c>. N meals = N × per meal. The kitchen
/// actually cooks <c>ceil(N ÷ YieldServings)</c> whole batches; one batch = per meal × YieldServings.
/// </para>
/// </summary>
internal sealed class MealCostCalculator(KitchenDbContext db, IUnitCostEstimator estimator, IProductDirectory products)
{
    public async Task<MealStandardCostResult?> StandardAsync(Guid mealId, int servings, DateOnly date, CancellationToken ct) =>
        (await StandardManyAsync([mealId], servings, date, ct)).GetValueOrDefault(mealId);

    /// <summary>FIX-3 (C10): several meals on one date in a fixed number of queries (meals, recipes, extras, prices, product
    /// names) - the dashboard's loops used to pay ~7 queries per meal. <see cref="StandardAsync"/> is this for one meal.</summary>
    public async Task<Dictionary<Guid, MealStandardCostResult>> StandardManyAsync(IReadOnlyCollection<Guid> mealIds, int servings, DateOnly date, CancellationToken ct)
    {
        Guid[] ids = [.. mealIds.Distinct()];
        Dictionary<Guid, MealStandardCostResult> results = [];
        if (ids.Length == 0)
        {
            return results;
        }

        List<Meal> meals = await db.Meals.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync(ct);
        var recipeRows = await db.RecipeIngredients.AsNoTracking()
            .Where(i => ids.Contains(i.MealId) && i.IsActive)
            .Select(i => new { i.MealId, i.ProductId, i.QuantityPerYield })
            .ToListAsync(ct);
        ILookup<Guid, MealCostExtra> extrasByMeal = (await db.MealCostExtras.AsNoTracking()
                .Where(e => ids.Contains(e.MealId) && e.IsActive).OrderBy(e => e.CreatedAtUtc).ToListAsync(ct))
            .ToLookup(e => e.MealId);
        Guid[] productIds = [.. recipeRows.Select(r => r.ProductId).Distinct()];
        Dictionary<Guid, (decimal? Price, PriceSource Source)> prices = await PricesAsync(productIds, date, ct);
        Dictionary<Guid, ProductRef> refs = productIds.Length == 0 ? [] : (await products.GetAsync(productIds, ct)).ToDictionary(p => p.Id);

        foreach (Meal meal in meals)
        {
            List<(Guid ProductId, decimal QuantityPerYield)> ingredients = [.. recipeRows.Where(r => r.MealId == meal.Id)
                .GroupBy(r => r.ProductId)
                .Select(g => (ProductId: g.Key, QuantityPerYield: g.Sum(i => i.QuantityPerYield)))];
            results[meal.Id] = Build(meal, ingredients, [.. extrasByMeal[meal.Id]], prices, refs, servings, date);
        }

        return results;
    }

    private static MealStandardCostResult Build(
        Meal meal, List<(Guid ProductId, decimal QuantityPerYield)> ingredients, List<MealCostExtra> extras,
        Dictionary<Guid, (decimal? Price, PriceSource Source)> prices, Dictionary<Guid, ProductRef> refs, int servings, DateOnly date)
    {
        int yield = meal.YieldServings;
        MealCostBlock Block(decimal meals)
        {
            List<MealCostLine> lines = [.. ingredients.Select(i =>
            {
                (decimal? price, PriceSource source) = prices.GetValueOrDefault(i.ProductId, (null, PriceSource.None));
                decimal qty = Math.Round(i.QuantityPerYield / yield * meals, 4);
                ProductRef? product = refs.GetValueOrDefault(i.ProductId);
                return new MealCostLine(
                    "Ingredient", i.ProductId, product?.NameAr ?? string.Empty, product?.UnitNameAr, qty, price,
                    price is { } p ? Math.Round(qty * p, 4) : null, source.ToString());
            }).OrderBy(l => l.NameAr, StringComparer.Ordinal)];
            decimal extrasPerMeal = extras.Sum(e => e.Basis == CostExtraBasis.PerMeal ? e.Amount : e.Amount / yield);
            lines.AddRange(extras.Select(e => new MealCostLine(
                "Extra", null, e.NameAr, null, 0, e.Amount,
                Math.Round((e.Basis == CostExtraBasis.PerMeal ? e.Amount : e.Amount / yield) * meals, 4), PriceSource.Manual.ToString(), e.Basis.ToString())));
            decimal ingredientsTotal = lines.Where(l => l.Kind == "Ingredient").Sum(l => l.Value ?? 0);
            decimal extrasTotal = Math.Round(extrasPerMeal * meals, 4);
            return new MealCostBlock(lines, ingredientsTotal, extrasTotal, ingredientsTotal + extrasTotal,
                lines.Count(l => l.Kind == "Ingredient" && l.Value is null));
        }

        int batches = (int)RecipeRequirement.Batches(servings, yield);
        return new MealStandardCostResult(
            meal.Id, meal.NameAr, meal.IsActive, date, yield, Block(1), servings, Block(servings), batches, batches * yield, batches * yield - servings,
            Block(yield));
    }

    /// <summary>The price of each product on <paramref name="date"/> with its source (the same order as the class doc).</summary>
    public async Task<Dictionary<Guid, (decimal? Price, PriceSource Source)>> PricesAsync(IReadOnlyCollection<Guid> productIds, DateOnly date, CancellationToken ct)
    {
        Dictionary<Guid, (decimal? Price, PriceSource Source)> result = [];
        if (productIds.Count == 0)
        {
            return result;
        }

        var manual = (await db.IngredientPrices.AsNoTracking()
                .Where(p => productIds.Contains(p.ProductId) && p.IsActive && p.KitchenId == null && p.EffectiveFrom <= date)
                .Select(p => new { p.ProductId, p.UnitPrice, p.EffectiveFrom, p.CreatedAtUtc })
                .ToListAsync(ct))
            .GroupBy(p => p.ProductId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.CreatedAtUtc).First().UnitPrice);
        foreach ((Guid product, decimal price) in manual)
        {
            result[product] = (price, PriceSource.Manual);
        }

        Guid[] rest = [.. productIds.Where(p => !manual.ContainsKey(p))];
        if (rest.Length > 0)
        {
            foreach ((Guid product, UnitCostEstimate estimate) in await estimator.EstimateAsync(rest, ct))
            {
                result[product] = estimate.UnitCost is { } value ? (value, PriceSource.Estimated) : (null, PriceSource.None);
            }
        }

        return result;
    }
}

/// <summary>MC-A1 (M3): the ONE writer of <c>MealStandardCosts</c> - called after a price, recipe or extras change is
/// saved; one snapshot per affected meal, dated today. Stages the rows; the caller saves.</summary>
internal static class MealStandardCostWriter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task SnapshotAsync(
        KitchenDbContext db, MealCostCalculator calculator, IReadOnlyCollection<Guid> mealIds, DateOnly today, DateTime nowUtc, CancellationToken ct)
    {
        foreach (Guid mealId in mealIds.Distinct())
        {
            if (await calculator.StandardAsync(mealId, 1, today, ct) is not { } standard)
            {
                continue;
            }

            db.MealStandardCosts.Add(MealStandardCost.Snapshot(
                mealId, today, standard.PerMeal.Total, standard.PerBatch.Total, standard.PerMeal.UnpricedCount,
                JsonSerializer.Serialize(standard.PerMeal, Json), nowUtc));
        }
    }

    /// <summary>FIX-3 (C10): per product, how many meals' active recipes use it - one query for the dashboard's price changes.</summary>
    public static async Task<Dictionary<Guid, int>> MealCountByProductAsync(KitchenDbContext db, IReadOnlyCollection<Guid> productIds, CancellationToken ct) =>
        productIds.Count == 0
            ? []
            : (await db.RecipeIngredients.AsNoTracking()
                    .Where(i => productIds.Contains(i.ProductId) && i.IsActive)
                    .Select(i => new { i.ProductId, i.MealId })
                    .Distinct()
                    .ToListAsync(ct))
                .GroupBy(x => x.ProductId)
                .ToDictionary(g => g.Key, g => g.Count());

    /// <summary>Every meal whose active recipe uses one of <paramref name="productIds"/> (a price change).</summary>
    public static async Task<List<Guid>> MealsUsingAsync(KitchenDbContext db, IReadOnlyCollection<Guid> productIds, CancellationToken ct) =>
        await db.RecipeIngredients.AsNoTracking()
            .Where(i => productIds.Contains(i.ProductId) && i.IsActive)
            .Select(i => i.MealId)
            .Distinct()
            .ToListAsync(ct);
}
