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

            foreach ((Guid productId, decimal need) in RecipeRequirement.For(meal, ingredients, line.PlannedServings))
            {
                required[productId] = required.TryGetValue(productId, out decimal existing) ? existing + need : need;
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
        Dictionary<Guid, decimal> reserved = await ReservedByReadyAsync(db, kitchenContext, plan.KitchenId, ct);

        // SE-A2: kitchen stock counts net of what Ready orders already hold (R1's reservation) - otherwise a
        // re-request asks for too little and readiness, which does reserve, never makes the order Ready.
        return
        [
            .. requirements
                .Select(r => (r.ProductId, Qty: r.RequiredQty
                    - Math.Max(0, r.AvailableQty - reserved.GetValueOrDefault(r.ProductId))
                    - inTransit.GetValueOrDefault(r.ProductId)))
                .Where(s => s.Qty > 0),
        ];
    }

    /// <summary>SE-A2: R1's reservation as quantities - the summed lines of the kitchen's Ready orders
    /// (stock they will consume at Produce). Read through <c>ApplyKitchenScope</c>; callers passed the scope.</summary>
    public static async Task<Dictionary<Guid, decimal>> ReservedByReadyAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, Guid kitchenId, CancellationToken ct)
    {
        IQueryable<Guid> ready = db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.KitchenId == kitchenId && o.Status == ProductionOrderStatus.Ready)
            .Select(o => o.Id);
        return await db.ProductionOrderLines
            .Where(l => ready.Contains(l.OrderId))
            .GroupBy(l => l.ProductId)
            .Select(g => new { ProductId = g.Key, Qty = g.Sum(l => l.ActualQty) })
            .ToDictionaryAsync(x => x.ProductId, x => x.Qty, ct);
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
