using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Planning;

/// <summary>KW-A: one copy of a plan's requirement and shortfall arithmetic, shared by
/// <c>GetProductionPlanRequirements</c>, <c>GenerateShortageRequest</c>, release (K4) and
/// re-request (K6).
/// <list type="bullet">
/// <item><see cref="RequirementsAsync"/> is <c>GetProductionPlanRequirements</c>' own computation,
/// unchanged: D-KIT-14's ceil rule summed per ingredient product; a kitchen-stock lot already expired
/// as of the plan's own <c>PlanDate</c> counts as unavailable.</item>
/// <item><see cref="ShortfallAsync"/> is <c>GenerateShortageRequest</c>'s own quantity: requirement -
/// kitchen stock - what is already in transit (KFIX-1/F4, Pending deliveries), positive rows only.</item>
/// </list>
/// The <c>lineIds</c> argument narrows the requirement to some of the plan's lines - release and
/// re-request pass the lines of the orders they target; the two original handlers pass null (every
/// line), so their behaviour is unchanged. Both reads go through <c>ApplyKitchenScope</c>; every
/// caller has already passed the plan's kitchen scope check.</summary>
internal static class PlanShortageCalculator
{
    public static async Task<IReadOnlyList<ProductionPlanRequirementItem>> RequirementsAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, ProductionPlan plan, IReadOnlyCollection<Guid>? lineIds, CancellationToken ct)
    {
        IQueryable<ProductionPlanLine> lineQuery = db.ProductionPlanLines.Where(l => l.PlanId == plan.Id);
        if (lineIds is not null)
        {
            lineQuery = lineQuery.Where(l => lineIds.Contains(l.Id));
        }

        List<ProductionPlanLine> lines = await lineQuery.ToListAsync(ct);
        if (lines.Count == 0)
        {
            return [];
        }

        Guid[] mealIds = [.. lines.Select(l => l.MealId).Distinct()];
        Dictionary<Guid, Meal> meals = await db.Meals.Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);
        List<RecipeIngredient> ingredients = await db.RecipeIngredients.Where(i => mealIds.Contains(i.MealId) && i.IsActive).ToListAsync(ct);

        Dictionary<Guid, decimal> required = [];
        foreach (ProductionPlanLine line in lines)
        {
            if (!meals.TryGetValue(line.MealId, out Meal? meal))
            {
                continue;
            }

            decimal scale = Math.Ceiling((decimal)line.PlannedServings / meal.YieldServings);
            foreach (RecipeIngredient ingredient in ingredients.Where(i => i.MealId == line.MealId))
            {
                decimal need = scale * ingredient.QuantityPerYield;
                required[ingredient.ProductId] = required.TryGetValue(ingredient.ProductId, out decimal existing) ? existing + need : need;
            }
        }

        Guid[] productIds = [.. required.Keys];
        var stockRows = await db.KitchenStock.ApplyKitchenScope(kitchenContext)
            .Where(s => s.KitchenId == plan.KitchenId && productIds.Contains(s.ProductId))
            .Select(s => new { s.ProductId, s.Quantity, s.ExpiryDate })
            .ToListAsync(ct);

        Dictionary<Guid, decimal> available = [];
        foreach (var row in stockRows)
        {
            bool expired = row.ExpiryDate is { } expiry && expiry < plan.PlanDate;
            if (expired)
            {
                continue;
            }

            available[row.ProductId] = available.TryGetValue(row.ProductId, out decimal existing) ? existing + row.Quantity : row.Quantity;
        }

        return [.. required.Select(kv =>
        {
            decimal avail = available.TryGetValue(kv.Key, out decimal a) ? a : 0;
            return new ProductionPlanRequirementItem(kv.Key, kv.Value, avail, Math.Max(0, kv.Value - avail));
        })];
    }

    public static async Task<IReadOnlyList<(Guid ProductId, decimal Qty)>> ShortfallAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, ProductionPlan plan, IReadOnlyCollection<Guid>? lineIds, CancellationToken ct)
    {
        IReadOnlyList<ProductionPlanRequirementItem> requirements = await RequirementsAsync(db, kitchenContext, plan, lineIds, ct);
        Dictionary<Guid, decimal> inTransit = await InTransitAsync(db, kitchenContext, plan.KitchenId, ct);

        return
        [
            .. requirements
                .Where(r => r.ShortfallQty > 0)
                .Select(r => (r.ProductId, Qty: r.ShortfallQty - (inTransit.TryGetValue(r.ProductId, out decimal qty) ? qty : 0)))
                .Where(s => s.Qty > 0),
        ];
    }

    /// <summary>KFIX-1/F4: quantities already issued into a Pending (not yet Received)
    /// <c>KitchenDelivery</c> for this kitchen, summed per product - the same
    /// <c>KitchenDeliveryStatus.Pending</c> definition of "in transit" <c>GetKitchenDashboard.cs</c>
    /// already uses.</summary>
    public static async Task<Dictionary<Guid, decimal>> InTransitAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, Guid kitchenId, CancellationToken ct)
    {
        IQueryable<Domain.Deliveries.KitchenDelivery> pendingDeliveries = db.KitchenDeliveries.ApplyKitchenScope(kitchenContext)
            .Where(d => d.KitchenId == kitchenId && d.Status == KitchenDeliveryStatus.Pending);

        return await db.KitchenDeliveryLines
            .Join(pendingDeliveries, l => l.DeliveryId, d => d.Id, (l, d) => l)
            .GroupBy(l => l.ProductId)
            .Select(g => new { ProductId = g.Key, Qty = g.Sum(l => l.IssuedQty) })
            .ToDictionaryAsync(x => x.ProductId, x => x.Qty, ct);
    }
}
