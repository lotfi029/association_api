using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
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
    ISupplierDirectory suppliers, IPurchaseOrderDirectory purchaseOrders, IEmployeeDirectory employees, TimeProvider timeProvider, ICurrentUser currentUser)
    : IQueryHandler<GetProductionReportQuery, ProductionReport>
{
    public async Task<Result<ProductionReport>> HandleAsync(GetProductionReportQuery query, CancellationToken ct = default)
    {
        var builder = new ProductionReportBuilder(db, kitchenContext, products, batches, estimator, suppliers, purchaseOrders, employees, timeProvider);
        ProductionReport? report = await builder.BuildAsync(query.OrderId, ct);
        // FIX-2 (D2): money, 4b and 4c only for the holders of Costing.View / DonationQuotes.View (the CSV reads this too).
        return report is null ? Result.Failure<ProductionReport>(ProductionErrors.NotFound) : Result.Success(CostVisibility.For(currentUser).Apply(report));
    }
}

/// <summary>Kitchen.Reports.View + the kitchen scope guard. SE-A3 (R1, plan level): one row per order of the plan
/// (every order the plan's lines ever had, cancelled ones included) and the same quantities, cost and money summed.
/// Final once the plan is Closed.</summary>
internal sealed class GetProductionPlanReportHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IBatchDirectory batches, IUnitCostEstimator estimator,
    ISupplierDirectory suppliers, IPurchaseOrderDirectory purchaseOrders, IEmployeeDirectory employees, TimeProvider timeProvider, ICurrentUser currentUser)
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
        List<Guid> orderIds = await db.ProductionPlanLines.Where(l => l.PlanId == plan.Id)
            .Join(db.ProductionOrders.ApplyKitchenScope(kitchenContext), l => l.Id, o => o.PlanLineId, (l, o) => new { o.Id, o.Number })
            .OrderBy(o => o.Number).Select(o => o.Id)
            .ToListAsync(ct);

        var builder = new ProductionReportBuilder(db, kitchenContext, products, batches, estimator, suppliers, purchaseOrders, employees, timeProvider);
        List<ProductionReport> reports = [];
        foreach (Guid orderId in orderIds)
        {
            if (await builder.BuildAsync(orderId, ct) is { } report)
            {
                reports.Add(report);
            }
        }

        // FIX-2 (B2): each row carries its order's share of the purchase order, so the rows add up to the PO once. An
        // order with no share rows shows the whole PO - those count once per PO in the totals.
        List<ProductionReportMoney> distinctMoney = [.. reports.Where(r => !r.Money.WholePurchaseOrder).Select(r => r.Money),
            .. reports
                .Where(r => r.Money.WholePurchaseOrder && r.Money.Lines.Count > 0)
                .GroupBy(r => r.Money.Lines[0].PurchaseOrderId)
                .Select(g => g.First().Money)];

        List<ProductionPlanReportRow> rows = [.. reports.Select(r => new ProductionPlanReportRow(
            r.Header.OrderId, r.Header.OrderNumber, r.Header.MealNameAr, r.Header.Status, r.Quantities.ServingsRequested, r.Quantities.ServingsProduced,
            r.Cost.ValuedCost, r.Cost.EstimatedFullCost, r.Money.EstimatedTotal, r.Money.ActualTotal, r.Money.MoneyStillNeeded))];

        return Result.Success(CostVisibility.For(currentUser).Apply(new ProductionPlanReport(
            plan.Id, plan.Number, kitchenName, seasonName, plan.PlanDate, plan.Status.ToString(), plan.Status == ProductionPlanStatus.Closed, rows,
            reports.Sum(r => r.Quantities.ServingsRequested), reports.Sum(r => r.Quantities.ServingsProduced ?? 0),
            reports.Sum(r => r.Quantities.Distributed), reports.Sum(r => r.Quantities.Wasted),
            reports.Sum(r => r.Cost.ValuedCost ?? 0), reports.Sum(r => r.Cost.EstimatedFullCost ?? 0),
            distinctMoney.Sum(m => m.EstimatedTotal ?? 0), distinctMoney.Sum(m => m.ActualTotal ?? 0), distinctMoney.Sum(m => m.MoneyStillNeeded ?? 0))));
    }
}
