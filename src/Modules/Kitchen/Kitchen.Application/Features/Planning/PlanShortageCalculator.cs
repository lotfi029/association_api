using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Planning;

/// <summary>KW-A: one copy of a plan's requirement and shortfall arithmetic, shared by
/// <c>GetProductionPlanRequirements</c>, <c>GenerateShortageRequest</c>, release (K4) and
/// re-request (K6).
/// <list type="bullet">
/// <item><see cref="RequirementsAsync"/>: D-KIT-14's ceil rule summed per ingredient product, against the kitchen's
/// <b>free</b> stock from <see cref="KitchenFreeStock"/> (FIX-1 A4, the one rule; FIX-4 M2: expiry measured against max(today,
/// plan date), minus what Ready orders reserve). A behaviour change for the plan-requirements read (rev R2): a lot that
/// expired since the plan's date, or that a Ready order holds, no longer shows as available.</item>
/// <item><see cref="ShortfallAsync"/>: requirement - free kitchen stock - what is already in transit (KFIX-1/F4, Pending
/// deliveries), positive rows only.</item>
/// </list>
/// The <c>lineIds</c> argument narrows the requirement to some of the plan's lines - release and
/// re-request pass the lines of the orders they target; the two original handlers pass null (every
/// line), so their behaviour is unchanged. Both reads go through <c>ApplyKitchenScope</c>; every
/// caller has already passed the plan's kitchen scope check.</summary>
internal static class PlanShortageCalculator
{
    public static async Task<IReadOnlyList<ProductionPlanRequirementItem>> RequirementsAsync(
        KitchenDbContext db, ProductionPlan plan, IReadOnlyCollection<Guid>? lineIds, DateOnly today, CancellationToken ct)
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

            foreach ((Guid productId, decimal need) in RecipeRequirement.For(meal, ingredients, line.PlannedServings))
            {
                required[productId] = required.TryGetValue(productId, out decimal existing) ? existing + need : need;
            }
        }

        // FIX-4 (M2): lots are counted only if they are still in date on the plan's own date (or today, if later).
        KitchenFreeStockSnapshot free = await KitchenFreeStock.ReadAsync(db, plan.KitchenId, [], KitchenFreeStock.AsOfFor(today, plan.PlanDate), ct);
        return [.. required.Select(kv =>
        {
            decimal avail = free.Free(kv.Key);
            return new ProductionPlanRequirementItem(kv.Key, kv.Value, avail, Math.Max(0, kv.Value - avail));
        })];
    }

    public static async Task<IReadOnlyList<(Guid ProductId, decimal Qty)>> ShortfallAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, ProductionPlan plan, IReadOnlyCollection<Guid>? lineIds, DateOnly today, CancellationToken ct)
    {
        // Available is already free stock (net of the Ready reservation, FIX-1 A4) - the SE-A2 KW11 fix lives in the rule.
        IReadOnlyList<ProductionPlanRequirementItem> requirements = await RequirementsAsync(db, plan, lineIds, today, ct);
        Dictionary<Guid, decimal> inTransit = await InTransitAsync(db, kitchenContext, plan.KitchenId, ct);
        return
        [
            .. requirements
                .Select(r => (r.ProductId, Qty: r.RequiredQty - r.AvailableQty - inTransit.GetValueOrDefault(r.ProductId)))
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
