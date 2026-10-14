using BuildingBlocks;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Application.Features.Planning;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Costing;

/// <summary>
/// FIX-5 (<c>KITCHEN-MEAL-COST-PLAN.md</c> §2): the ONE place the cost of one meal in a batch is computed - behind
/// <c>GET /api/production-orders/{id}/meal-cost</c>, R1's cost section, the plan report rows and live R2. <c>new</c>-ed by
/// its callers (Application scans handlers only).
/// <list type="bullet">
/// <item><b>Produced</b> (a meal batch exists): servings = the batch's <c>ProducedQty</c>; each line = the actual consumption
/// of the product - money = Σ qty × receipt unit value for valued rows + Σ qty × the estimate frozen at produce for unvalued
/// rows (FIX-2 B3). So the computed batch money equals the order's <c>EstimatedFullCost</c> (V2). An order produced before
/// FIX-2 has no frozen estimates: its unvalued rows use today's E4 estimate and the result says
/// <c>EstimatesLive</c>.</item>
/// <item><b>Planned</b> (every other status, Cancelled included): servings = the servings the order's whole batches make,
/// <c>ceil(Servings ÷ yield) × yield</c> (FIX-6 N2: the lines are sized for whole batches, so dividing by the requested
/// <c>Servings</c> overstated the cost per meal); <c>RequestedServings</c> is the order's own <c>Servings</c>. Each line = the
/// order's lines (<c>ActualQty</c>) × the unit value from <see cref="IIngredientValueSource"/> on the expiry cut-off of FIX-4
/// M2 (max(today, plan date); today for a manual order).</item>
/// </list>
/// Computed batch money = Σ line money; used = the override if set (<see cref="ProductionOrder.BatchMoneyOverride"/>), else
/// computed. Per meal = the unrounded values ÷ servings; the DTO rounds (4 dp quantities and unit values - FIX-6 n3, they
/// are rates - 2 dp money). Kitchen reads go through <c>ApplyKitchenScope</c>; set-based for many orders (no per-order query - FIX-3 C10).
/// </summary>
internal sealed class BatchMealCostCalculator(
    KitchenDbContext db, IKitchenContext kitchenContext, IIngredientValueSource values, IUnitCostEstimator estimator,
    IProductDirectory products, IEmployeeDirectory employees, TimeProvider timeProvider)
{
    public const string Planned = "Planned";
    public const string Produced = "Produced";

    public async Task<Result<MealCost>> ComputeAsync(Guid orderId, CancellationToken ct)
    {
        if (!await db.ProductionOrders.ApplyKitchenScope(kitchenContext).AnyAsync(o => o.Id == orderId, ct))
        {
            return Result.Failure<MealCost>(ProductionErrors.NotFound);
        }

        IReadOnlyDictionary<Guid, MealCost> costs = await ComputeManyAsync([orderId], ct);
        return costs.TryGetValue(orderId, out MealCost? cost) ? Result.Success(cost) : Result.Failure<MealCost>(CostingErrors.NoServings);
    }

    /// <summary>The meal cost of every order in scope among <paramref name="orderIds"/>; an order with no servings (not
    /// reachable through normal flows) is left out.</summary>
    public async Task<IReadOnlyDictionary<Guid, MealCost>> ComputeManyAsync(IReadOnlyCollection<Guid> orderIds, CancellationToken ct)
    {
        Guid[] ids = [.. orderIds.Distinct()];
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, MealCost>();
        }

        List<ProductionOrder> orders = await db.ProductionOrders.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(o => ids.Contains(o.Id))
            .ToListAsync(ct);
        Guid[] mealIds = [.. orders.Select(o => o.MealId).Distinct()];
        var meals = await db.Meals.AsNoTracking()
            .Where(m => mealIds.Contains(m.Id))
            .Select(m => new { m.Id, m.NameAr, m.YieldServings })
            .ToDictionaryAsync(m => m.Id, ct);
        var batches = (await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
                .Where(b => ids.Contains(b.ProductionOrderId))
                .Select(b => new { b.ProductionOrderId, b.ProducedQty, b.ProducedAtUtc })
                .ToListAsync(ct))
            .ToDictionary(b => b.ProductionOrderId);

        HashSet<Guid> producedIds = [.. orders.Where(o => o.Status == ProductionOrderStatus.Produced && batches.ContainsKey(o.Id)).Select(o => o.Id)];
        Guid[] producedArray = [.. producedIds];
        ILookup<Guid, ProductionConsumption> consumption = (await db.ProductionConsumption.AsNoTracking()
                .Where(c => producedArray.Contains(c.OrderId))
                .ToListAsync(ct))
            .ToLookup(c => c.OrderId);
        Guid[] plannedIds = [.. orders.Where(o => !producedIds.Contains(o.Id)).Select(o => o.Id)];
        // KX (C4): an overhead extra's line is valued apart - never in the batch money; a charged extra is, and is split out.
        var plannedRows = await db.ProductionOrderLines.AsNoTracking()
            .Where(l => plannedIds.Contains(l.OrderId))
            .Select(l => new { l.OrderId, l.ProductId, l.ActualQty, l.IsExtra, l.ChargeToOverhead })
            .ToListAsync(ct);
        ILookup<Guid, (Guid ProductId, decimal Qty)> plannedLines = plannedRows.Where(l => !l.ChargeToOverhead)
            .ToLookup(l => l.OrderId, l => (l.ProductId, l.ActualQty));
        ILookup<Guid, (Guid ProductId, decimal Qty)> plannedCharged = plannedRows.Where(l => l.IsExtra && !l.ChargeToOverhead)
            .ToLookup(l => l.OrderId, l => (l.ProductId, l.ActualQty));
        ILookup<Guid, (Guid ProductId, decimal Qty)> plannedOverhead = plannedRows.Where(l => l.ChargeToOverhead)
            .ToLookup(l => l.OrderId, l => (l.ProductId, l.ActualQty));
        HashSet<Guid> withExtras = [.. await db.ProductionOrderLines.AsNoTracking()
            .Where(l => ids.Contains(l.OrderId) && l.IsExtra).Select(l => l.OrderId).Distinct().ToListAsync(ct)];

        // FIX-4 (M2) cut-off for the planned orders: max(today, plan date), today for a manual order.
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Guid[] lineIds = [.. orders.Where(o => plannedIds.Contains(o.Id) && o.PlanLineId is not null).Select(o => o.PlanLineId!.Value).Distinct()];
        Dictionary<Guid, DateOnly> planDateOfLine = lineIds.Length == 0
            ? []
            : await db.ProductionPlanLines.Where(l => lineIds.Contains(l.Id))
                .Join(db.ProductionPlans.ApplyKitchenScope(kitchenContext), l => l.PlanId, p => p.Id, (l, p) => new { l.Id, p.PlanDate })
                .ToDictionaryAsync(x => x.Id, x => x.PlanDate, ct);
        DateOnly AsOf(ProductionOrder o) =>
            KitchenFreeStock.AsOfFor(today, o.PlanLineId is { } line && planDateOfLine.TryGetValue(line, out DateOnly d) ? d : null);

        // One port call per (kitchen, cut-off) - not one per order.
        Dictionary<(Guid KitchenId, DateOnly AsOf), IReadOnlyDictionary<Guid, IngredientUnitValue>> valuesByKey = [];
        foreach (IGrouping<(Guid KitchenId, DateOnly AsOf), ProductionOrder> group in orders.Where(o => plannedIds.Contains(o.Id)).GroupBy(o => (o.KitchenId, AsOf: AsOf(o))))
        {
            Guid[] groupProducts = [.. group.SelectMany(o => plannedLines[o.Id].Concat(plannedOverhead[o.Id]).Select(l => l.ProductId)).Distinct()];
            valuesByKey[group.Key] = await values.GetUnitValuesAsync(group.Key.KitchenId, groupProducts, group.Key.AsOf, ct);
        }

        // A produced order from before FIX-2 (no frozen estimates) prices its unvalued rows at today's E4 estimate.
        Guid[] liveProducts = [.. orders.Where(o => producedIds.Contains(o.Id) && o.UnpricedCount is null)
            .SelectMany(o => consumption[o.Id].Where(c => c.UnitValue is null).Select(c => c.ProductId)).Distinct()];
        IReadOnlyDictionary<Guid, UnitCostEstimate> liveEstimates = liveProducts.Length == 0
            ? new Dictionary<Guid, UnitCostEstimate>()
            : await estimator.EstimateAsync(liveProducts, ct);

        Guid[] allProducts = [.. consumption.SelectMany(g => g.Select(c => c.ProductId)).Union(plannedLines.SelectMany(g => g.Select(l => l.ProductId))).Distinct()];
        Dictionary<Guid, ProductRef> productRefs = allProducts.Length == 0 ? [] : (await products.GetAsync(allProducts, ct)).ToDictionary(p => p.Id);
        Guid[] overriders = [.. orders.Where(o => o.BatchMoneyOverriddenBy is not null).Select(o => o.BatchMoneyOverriddenBy!.Value).Distinct()];
        Dictionary<Guid, string> overriderNames = overriders.Length == 0
            ? []
            : (await employees.GetAsync(overriders, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);

        Dictionary<Guid, MealCost> result = [];
        foreach (ProductionOrder order in orders)
        {
            bool produced = producedIds.Contains(order.Id);
            // FIX-6 (N2): planned = the servings the whole batches make (the lines are sized for them), not the request.
            decimal servings = produced
                ? batches[order.Id].ProducedQty
                : meals.TryGetValue(order.MealId, out var meal) && meal.YieldServings > 0
                    ? RecipeRequirement.Batches(order.Servings, meal.YieldServings) * meal.YieldServings
                    : order.Servings;
            if (servings <= 0)
            {
                continue;
            }

            List<(Guid ProductId, decimal Qty, decimal Money, decimal? UnitValue, string Source)> raw = produced
                ? ProducedLines(consumption[order.Id].Where(c => !c.ChargeToOverhead), order.UnpricedCount is null, liveEstimates)
                : PlannedLines(plannedLines[order.Id], valuesByKey[(order.KitchenId, AsOf(order))]);

            // KX (C4/X-D19, R4): the split, only on an order with extras (null otherwise - an older order reads as before).
            // Produced: the charged and overhead money frozen at produce (null read as 0); planned: valued now, like the lines.
            decimal? recipe = null, extrasCharged = null, overheadMoney = null;
            if (withExtras.Contains(order.Id))
            {
                if (produced)
                {
                    extrasCharged = order.ExtrasChargedCost ?? 0;
                    overheadMoney = order.OverheadCost ?? 0;
                }
                else
                {
                    IReadOnlyDictionary<Guid, IngredientUnitValue> unitValues = valuesByKey[(order.KitchenId, AsOf(order))];
                    extrasCharged = PlannedLines(plannedCharged[order.Id], unitValues).Sum(l => l.Money);
                    overheadMoney = PlannedLines(plannedOverhead[order.Id], unitValues).Sum(l => l.Money);
                }

                recipe = raw.Sum(l => l.Money) - extrasCharged;
            }

            decimal computed = raw.Sum(l => l.Money);
            decimal used = order.BatchMoneyOverride ?? computed;
            MealCostOverride? overrideBlock = order.BatchMoneyOverride is { } amount
                ? new MealCostOverride(
                    amount, order.BatchMoneyOverrideNote ?? string.Empty, order.BatchMoneyOverriddenBy,
                    order.BatchMoneyOverriddenBy is { } by ? overriderNames.GetValueOrDefault(by) : null, order.BatchMoneyOverriddenAtUtc!.Value)
                : null;
            bool setBeforeProduce = overrideBlock is not null && produced && order.BatchMoneyOverriddenAtUtc < batches[order.Id].ProducedAtUtc;
            bool estimatesLive = produced && order.UnpricedCount is null && consumption[order.Id].Any(c => c.UnitValue is null);

            List<MealCostLine> lines = [.. raw.Select(l =>
            {
                ProductRef? product = productRefs.GetValueOrDefault(l.ProductId);
                return new MealCostLine(
                    l.ProductId, product?.NameAr ?? string.Empty, product?.UnitNameAr,
                    Math.Round(l.Qty, 4), Math.Round(l.Qty / servings, 4), l.UnitValue is { } v ? Math.Round(v, 4) : null, l.Source,
                    Math.Round(l.Money, 2), Math.Round(l.Money / servings, 2));
            }).OrderBy(l => l.ProductNameAr, StringComparer.Ordinal)];

            result[order.Id] = new MealCost(
                order.Id, order.Number, meals.GetValueOrDefault(order.MealId)?.NameAr ?? string.Empty, order.Status.ToString(),
                produced ? Produced : Planned, estimatesLive, servings, lines, Math.Round(computed, 2), overrideBlock, setBeforeProduce,
                Math.Round(used, 2), Math.Round(used / servings, 2), Math.Round(computed / servings, 2),
                lines.Count(l => l.ValueSource == IngredientValueSources.None), order.Servings,
                recipe is { } r ? Math.Round(r, 2) : null, extrasCharged is { } x ? Math.Round(x, 2) : null,
                overheadMoney is { } h ? Math.Round(h, 2) : null);
        }

        return result;
    }

    /// <summary>The actual consumption per product: valued rows at their receipt value, unvalued ones at the estimate
    /// frozen at produce (or today's E4 estimate before FIX-2). The weakest source wins for a mixed product.</summary>
    private static List<(Guid ProductId, decimal Qty, decimal Money, decimal? UnitValue, string Source)> ProducedLines(
        IEnumerable<ProductionConsumption> rows, bool live, IReadOnlyDictionary<Guid, UnitCostEstimate> liveEstimates) =>
        [.. rows.GroupBy(c => c.ProductId).Select(g =>
        {
            decimal qty = g.Sum(c => c.Quantity);
            decimal money = 0;
            decimal pricedQty = 0;
            bool anyUnvalued = false;
            bool anyUnpriced = false;
            foreach (ProductionConsumption c in g)
            {
                if (c.UnitValue is { } value)
                {
                    money += c.Quantity * value;
                    pricedQty += c.Quantity;
                    continue;
                }

                anyUnvalued = true;
                decimal? estimate = live ? liveEstimates.GetValueOrDefault(c.ProductId)?.UnitCost : c.EstimatedUnitValue;
                if (estimate is { } e)
                {
                    money += c.Quantity * e;
                    pricedQty += c.Quantity;
                }
                else
                {
                    anyUnpriced = true;
                }
            }

            string source = anyUnpriced ? IngredientValueSources.None : anyUnvalued ? IngredientValueSources.Estimate : IngredientValueSources.Actual;
            // FIX-6 (n5): «بلا سعر» shows no unit value; otherwise the money ÷ the priced quantity only.
            decimal? unitValue = source != IngredientValueSources.None && pricedQty > 0 ? money / pricedQty : null;
            return (g.Key, qty, money, unitValue, source);
        })];

    /// <summary>The order's lines valued through the port (none → 0, flagged).</summary>
    private static List<(Guid ProductId, decimal Qty, decimal Money, decimal? UnitValue, string Source)> PlannedLines(
        IEnumerable<(Guid ProductId, decimal Qty)> lines, IReadOnlyDictionary<Guid, IngredientUnitValue> unitValues) =>
        [.. lines.GroupBy(l => l.ProductId).Select(g =>
        {
            decimal qty = g.Sum(l => l.Qty);
            IngredientUnitValue? value = unitValues.GetValueOrDefault(g.Key);
            decimal? unit = value?.UnitValue;
            return (g.Key, qty, qty * (unit ?? 0), unit, value?.Source ?? IngredientValueSources.None);
        })];
}
