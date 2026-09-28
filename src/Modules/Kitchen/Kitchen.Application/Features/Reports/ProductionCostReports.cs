using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Reports;

/// <summary>Kitchen.Reports.View + the kitchen scope guard. SE-A3 (R1): the production cost report for any order
/// (sections 1-8, <see cref="ProductionReportBuilder"/>); out of scope → 404.</summary>
internal sealed class GetProductionReportHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IBatchDirectory batches, IUnitCostEstimator estimator,
    ISupplierDirectory suppliers, IPurchaseOrderDirectory purchaseOrders, IEmployeeDirectory employees, IIngredientValueSource values,
    TimeProvider timeProvider, ICurrentUser currentUser)
    : IQueryHandler<GetProductionReportQuery, ProductionReport>
{
    public async Task<Result<ProductionReport>> HandleAsync(GetProductionReportQuery query, CancellationToken ct = default)
    {
        var builder = new ProductionReportBuilder(db, kitchenContext, products, batches, estimator, suppliers, purchaseOrders, employees, values, timeProvider);
        ProductionReport? report = await builder.BuildAsync(query.OrderId, ct);
        // FIX-2 (D2): money and the meal cost (FIX-5) only for the holders of Costing.View (the CSV reads this too).
        return report is null ? Result.Failure<ProductionReport>(ProductionErrors.NotFound) : Result.Success(CostVisibility.For(currentUser).Apply(report));
    }
}

/// <summary>Kitchen.Reports.View + the kitchen scope guard. SE-A3 (R1, plan level): one row per order of the plan
/// (every order the plan's lines ever had, cancelled ones included) and the same quantities, cost and money summed.
/// Final once the plan is Closed.
/// <para>
/// <b>FIX-3 (C10, rev R15):</b> loaded set-based - every order of the plan in a handful of queries (orders, batches,
/// consumption, shares, POs and their lines, distributions, waste) instead of the whole single-order report per order
/// (~30 queries each) - and the row math is <see cref="ProductionReportMath"/>, the same functions the single-order report
/// uses, so each row equals its order's own report. FIX-2 (B2): each row is the order's share of its PO; the totals count
/// each purchase order once (the rows add up to them). FIX-5: each row also carries its batch money (used - the override if
/// set) and money per meal from <see cref="Costing.BatchMealCostCalculator"/>, one set-based call for the whole plan.
/// </para></summary>
internal sealed class GetProductionPlanReportHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IUnitCostEstimator estimator, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    IIngredientValueSource values, IProductDirectory products, IEmployeeDirectory employees, TimeProvider timeProvider)
    : IQueryHandler<GetProductionPlanReportQuery, ProductionPlanReport>
{
    public async Task<Result<ProductionPlanReport>> HandleAsync(GetProductionPlanReportQuery query, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(p => p.Id == query.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure<ProductionPlanReport>(PlanErrors.NotFound);
        }

        string kitchenName = await db.Kitchens.Where(k => k.Id == plan.KitchenId).Select(k => k.NameAr).FirstAsync(ct);
        string? seasonName = plan.SeasonId is { } seasonId
            ? await db.Seasons.ApplyKitchenScope(kitchenContext).Where(s => s.Id == seasonId).Select(s => s.NameAr).FirstOrDefaultAsync(ct)
            : null;
        List<ProductionOrder> orders = await db.ProductionPlanLines.Where(l => l.PlanId == plan.Id)
            .Join(db.ProductionOrders.ApplyKitchenScope(kitchenContext).AsNoTracking(), l => l.Id, o => o.PlanLineId, (l, o) => o)
            .OrderBy(o => o.Number)
            .ToListAsync(ct);
        Guid[] orderIds = [.. orders.Select(o => o.Id)];
        Guid[] mealIds = [.. orders.Select(o => o.MealId).Distinct()];
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking().Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        var batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(b => orderIds.Contains(b.ProductionOrderId))
            .Select(b => new { b.Id, b.ProductionOrderId, b.ProducedQty })
            .ToListAsync(ct);
        var producedByOrder = batches.ToDictionary(b => b.ProductionOrderId, b => b.ProducedQty);
        Guid[] batchIds = [.. batches.Select(b => b.Id)];
        ILookup<Guid, ProductionConsumption> consumption = (await db.ProductionConsumption.AsNoTracking()
                .Where(c => orderIds.Contains(c.OrderId)).ToListAsync(ct))
            .ToLookup(c => c.OrderId);
        // The same product list the single-order report passes (order lines ∪ consumption), so the shared math sees
        // identical inputs - not only the consumed products whose totals happen to match today.
        ILookup<Guid, Guid> lineProducts = (await db.ProductionOrderLines.AsNoTracking()
                .Where(l => orderIds.Contains(l.OrderId)).Select(l => new { l.OrderId, l.ProductId }).ToListAsync(ct))
            .ToLookup(l => l.OrderId, l => l.ProductId);

        // Live estimates only for the orders that don't carry frozen ones (open, or produced before FIX-2).
        Guid[] liveProducts = [.. orders.Where(o => !(o.Status == ProductionOrderStatus.Produced && o.UnpricedCount is not null))
            .SelectMany(o => lineProducts[o.Id].Concat(consumption[o.Id].Select(c => c.ProductId))).Distinct()];
        IReadOnlyDictionary<Guid, UnitCostEstimate> estimates = liveProducts.Length == 0
            ? new Dictionary<Guid, UnitCostEstimate>()
            : await estimator.EstimateAsync(liveProducts, ct);

        Guid[] poIds = [.. orders.Where(o => o.PurchaseOrderId is not null).Select(o => o.PurchaseOrderId!.Value).Distinct()];
        // FIX-4 (M3): every share on the plan's POs, so "the PO has shares" is known per PO, not per order.
        var shareRows = await db.ProductionOrderPurchaseShares.AsNoTracking()
            .Where(s => poIds.Contains(s.PurchaseOrderId))
            .Select(s => new { s.ProductionOrderId, s.PurchaseOrderId, s.ProductId, s.MissingQty })
            .ToListAsync(ct);
        HashSet<Guid> posWithShares = [.. shareRows.Select(s => s.PurchaseOrderId)];
        Dictionary<Guid, PurchaseOrderRef> poRefs = poIds.Length == 0 ? [] : (await purchaseOrders.GetAsync(poIds, ct)).ToDictionary(p => p.Id);
        IReadOnlyDictionary<Guid, IReadOnlyList<PurchaseOrderLineRef>> poLines = await purchaseOrders.GetLinesManyAsync(poIds, ct);

        var distributed = await db.MealDistributionAllocations
            .Where(a => batchIds.Contains(a.MealBatchId))
            .Join(db.MealDistributionLines, a => a.LineId, l => l.Id, (a, l) => new { a.MealBatchId, a.Qty, l.DistributionId })
            .Join(db.MealDistributions.ApplyKitchenScope(kitchenContext).Where(d => d.Status == DocumentStatus.Confirmed), x => x.DistributionId, d => d.Id,
                (x, d) => new { x.MealBatchId, x.Qty })
            .ToListAsync(ct);
        decimal wasted = await db.MealWaste.ApplyKitchenScope(kitchenContext).Where(w => batchIds.Contains(w.MealBatchId)).SumAsync(w => w.Quantity, ct);

        static string NoName(Guid _) => string.Empty;
        List<(ProductionOrder Order, ProductionReportCost Cost, ProductionReportMoney Money)> computed = [.. orders.Select(o =>
        {
            List<ProductionConsumption> used = [.. consumption[o.Id]];
            decimal? produced = producedByOrder.TryGetValue(o.Id, out decimal p) ? p : null;
            Guid[] productIds = [.. lineProducts[o.Id].Union(used.Select(c => c.ProductId)).Distinct()];
            ProductionReportCost cost = ProductionReportMath.Cost(o, productIds, used, estimates, produced, NoName);
            PurchaseOrderRef? po = o.PurchaseOrderId is { } id ? poRefs.GetValueOrDefault(id) : null;
            Dictionary<Guid, decimal> shares = po is null
                ? []
                : shareRows.Where(s => s.ProductionOrderId == o.Id && s.PurchaseOrderId == po.Id).ToDictionary(s => s.ProductId, s => s.MissingQty);
            ProductionReportMoney money = ProductionReportMath.Money(po, po is null ? [] : poLines.GetValueOrDefault(po.Id) ?? [], shares,
                po is not null && posWithShares.Contains(po.Id), NoName);
            return (o, cost, money);
        })];

        // FIX-2 (B2): each row carries its order's share, so the rows add up to the PO once. A PO with no share rows (FIX-4 M3)
        // shows the whole PO - those count once per PO in the totals.
        List<ProductionReportMoney> distinctMoney = [.. computed.Where(c => !c.Money.WholePurchaseOrder).Select(c => c.Money),
            .. computed
                .Where(c => c.Money.WholePurchaseOrder && c.Money.Lines.Count > 0)
                .GroupBy(c => c.Money.Lines[0].PurchaseOrderId)
                .Select(g => g.First().Money)];

        IReadOnlyDictionary<Guid, MealCost> mealCosts = await new Costing.BatchMealCostCalculator(db, kitchenContext, values, estimator, products, employees, timeProvider)
            .ComputeManyAsync([.. orders.Select(o => o.Id)], ct);

        List<ProductionPlanReportRow> rows = [.. computed.Select(c => new ProductionPlanReportRow(
            c.Order.Id, c.Order.Number, mealNames.GetValueOrDefault(c.Order.MealId) ?? string.Empty, c.Order.Status.ToString(), c.Order.Servings,
            producedByOrder.TryGetValue(c.Order.Id, out decimal p) ? p : null,
            c.Cost.ValuedCost, c.Cost.EstimatedFullCost, c.Money.EstimatedTotal, c.Money.ActualTotal, c.Money.MoneyStillNeeded,
            c.Money.WholePurchaseOrder, mealCosts.GetValueOrDefault(c.Order.Id)?.BatchMoney, mealCosts.GetValueOrDefault(c.Order.Id)?.MoneyPerMeal,
            mealCosts.GetValueOrDefault(c.Order.Id)?.Override is not null))];

        return Result.Success(CostVisibility.For(currentUser).Apply(new ProductionPlanReport(
            plan.Id, plan.Number, kitchenName, seasonName, plan.PlanDate, plan.Status.ToString(), plan.Status == ProductionPlanStatus.Closed, rows,
            orders.Sum(o => o.Servings), batches.Sum(b => b.ProducedQty), distributed.Sum(d => (decimal)d.Qty), wasted,
            computed.Sum(c => c.Cost.ValuedCost ?? 0), computed.Sum(c => c.Cost.EstimatedFullCost ?? 0),
            distinctMoney.Sum(m => m.EstimatedTotal ?? 0), distinctMoney.Sum(m => m.ActualTotal ?? 0), distinctMoney.Sum(m => m.MoneyStillNeeded ?? 0))));
    }
}
