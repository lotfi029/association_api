using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetProductionCostReportValidator : AbstractValidator<GetProductionCostReportQuery>
{
    public GetProductionCostReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

/// <summary>Kitchen.Reports.View/.Export. Every K7-produced order (<see cref="ProductionOrderStatus.Produced"/>
/// only - a Draft or Cancelled order has no real cost to report).</summary>
internal sealed class GetProductionCostReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser)
    : IQueryHandler<GetProductionCostReportQuery, ProductionCostReportPage>
{
    public async Task<Result<ProductionCostReportPage>> HandleAsync(GetProductionCostReportQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionOrder> orders = db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.Status == ProductionOrderStatus.Produced);

        if (query.KitchenId is { } kitchenId)
        {
            orders = orders.Where(o => o.KitchenId == kitchenId);
        }

        if (query.MealId is { } mealId)
        {
            orders = orders.Where(o => o.MealId == mealId);
        }

        if (query.FromDate is { } fromDate)
        {
            orders = orders.Where(o => o.ProductionDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            orders = orders.Where(o => o.ProductionDate <= toDate);
        }

        int totalCount = await orders.CountAsync(ct);

        List<ProductionCostReportRow> items = await orders
            .OrderByDescending(o => o.Number).ThenBy(o => o.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(o => new ProductionCostReportRow(o.Id, o.Number, o.KitchenId, o.MealId, o.ProductionDate, o.Servings, o.TotalCost, o.ValuedQty, o.UnvaluedQty))
            .ToListAsync(ct);

        // FIX-2 (D2): the cost column only for Kitchen.Costing.View.
        if (!currentUser.HasPermission(KitchenPermissions.Costing.View))
        {
            items = [.. items.Select(i => i with { TotalCost = null })];
        }

        return Result.Success(new ProductionCostReportPage(items, totalCount));
    }
}

internal sealed class GetPlannedVsProducedReportValidator : AbstractValidator<GetPlannedVsProducedReportQuery>
{
    public GetPlannedVsProducedReportValidator() => this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
}

/// <summary>Kitchen.Reports.View/.Export. Every plan line, left-joined to its own live
/// (non-Cancelled) production order if one exists (K9's own R4 "live order" definition) - a line
/// with no order yet shows <c>OrderId: null</c>, never hidden from the report.</summary>
internal sealed class GetPlannedVsProducedReportHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetPlannedVsProducedReportQuery, PlannedVsProducedReportPage>
{
    public async Task<Result<PlannedVsProducedReportPage>> HandleAsync(GetPlannedVsProducedReportQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionPlan> plans = db.ProductionPlans.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            plans = plans.Where(p => p.KitchenId == kitchenId);
        }

        Guid[] planIds = await plans.Select(p => p.Id).ToArrayAsync(ct);

        IQueryable<ProductionPlanLine> lines = db.ProductionPlanLines.Where(l => planIds.Contains(l.PlanId));

        int totalCount = await lines.CountAsync(ct);

        var pageLines = await lines
            .OrderBy(l => l.PlanId).ThenBy(l => l.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(l => new { l.Id, l.PlanId, l.MealId, l.PlannedServings })
            .ToListAsync(ct);

        Guid[] lineIds = [.. pageLines.Select(l => l.Id)];
        var orders = await db.ProductionOrders
            .Where(o => o.PlanLineId != null && lineIds.Contains(o.PlanLineId!.Value) && o.Status != ProductionOrderStatus.Cancelled)
            .Select(o => new { o.Id, PlanLineId = o.PlanLineId!.Value, o.Servings, o.Status })
            .ToListAsync(ct);
        var ordersByLine = orders.ToDictionary(o => o.PlanLineId);

        Dictionary<Guid, decimal> producedQtyByOrder = await db.MealBatches
            .Where(b => orders.Select(o => o.Id).Contains(b.ProductionOrderId))
            .Select(b => new { b.ProductionOrderId, b.ProducedQty })
            .ToDictionaryAsync(x => x.ProductionOrderId, x => x.ProducedQty, ct);

        Dictionary<Guid, string> planNumbers = await plans.Where(p => planIds.Contains(p.Id)).Select(p => new { p.Id, p.Number }).ToDictionaryAsync(p => p.Id, p => p.Number, ct);

        List<PlannedVsProducedReportRow> items = [.. pageLines.Select(l =>
        {
            ordersByLine.TryGetValue(l.Id, out var order);
            decimal? producedQty = order is not null && producedQtyByOrder.TryGetValue(order.Id, out decimal qty) ? qty : null;
            return new PlannedVsProducedReportRow(
                l.PlanId, planNumbers[l.PlanId], l.Id, l.MealId, l.PlannedServings,
                order?.Id, order?.Servings, producedQty, order?.Status.ToString());
        })];

        return Result.Success(new PlannedVsProducedReportPage(items, totalCount));
    }
}
