using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Production;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Kitchen.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Reports;

/// <summary>KV2-K10: the shared filter. Kitchen scope first (ApplyKitchenScope), then the caller's own narrowing - a filter never
/// widens the scope. Every query below reads a bounded number of times whatever the row count (no per-row query).</summary>
internal static class ReportFilters
{
    public static IQueryable<ProductionLine> Lines(KitchenDbContext db, IKitchenContext ctx, IKitchenReportQuery q)
    {
        (Guid? kitchen, Guid? season, Guid? meal, DateOnly? from, DateOnly? to) = (q.KitchenId, q.SeasonId, q.MealId, q.From, q.To);
        return db.ProductionLines.ApplyKitchenScope(ctx).AsNoTracking()
            .Where(l => (kitchen == null || l.KitchenId == kitchen) && (season == null || l.SeasonId == season) && (meal == null || l.MealId == meal)
                && (from == null || l.PlannedDate >= from) && (to == null || l.PlannedDate <= to));
    }

    public static async Task<Dictionary<Guid, string>> MealNamesAsync(KitchenDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        List<Guid> list = [.. ids.Distinct()];
        return list.Count == 0 ? [] : await db.Meals.AsNoTracking().Where(m => list.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
    }

    public static DateOnly LocalDate(DateTime utc) => OrganizationCalendar.ToLocalDate(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    public static decimal? Money(bool visible, decimal? value) => visible ? value : null;
}

/// <summary>The common rules of every row report: a valid range and the optional page pair.</summary>
internal abstract class KitchenReportValidator<T> : AbstractValidator<T>
    where T : IKitchenReportQuery
{
    protected KitchenReportValidator()
    {
        this.ApplyDateRangeRules(q => q.From, q => q.To);
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

internal sealed class GetMissedReportValidator : KitchenReportValidator<GetMissedReportQuery>;

internal sealed class GetPlanningHistoryReportValidator : KitchenReportValidator<GetPlanningHistoryReportQuery>;

internal sealed class GetProductionCostReportValidator : KitchenReportValidator<GetProductionCostReportQuery>;

internal sealed class GetMaterialsReportValidator : KitchenReportValidator<GetMaterialsReportQuery>;

internal sealed class GetProductionTimeReportValidator : KitchenReportValidator<GetProductionTimeReportQuery>;

internal sealed class GetDistributionReportValidator : KitchenReportValidator<GetDistributionReportQuery>;

internal sealed class GetRequestsReportValidator : KitchenReportValidator<GetRequestsReportQuery>;

internal sealed class GetCostPerServingReportValidator : KitchenReportValidator<GetCostPerServingReportQuery>;

internal sealed class GetTransfersReportValidator : KitchenReportValidator<GetTransfersReportQuery>;

internal sealed class GetExpiryReportValidator : AbstractValidator<GetExpiryReportQuery>
{
    public GetExpiryReportValidator() => RuleFor(q => q.WithinHours).InclusiveBetween(1, 24 * 90).When(q => q.WithinHours is not null);
}

// ---------------------------------------------------------------- RP-3 / RP-4 (planning)

/// <summary>RP-3: Closed plans with missed servings (the D7 reason, or the user's), newest end first.</summary>
internal sealed class GetMissedReportHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetMissedReportQuery, IReadOnlyList<MissedReportRow>>
{
    public async Task<Result<IReadOnlyList<MissedReportRow>>> HandleAsync(GetMissedReportQuery q, CancellationToken ct = default)
    {
        (Guid? kitchen, Guid? season, Guid? meal, DateOnly? from, DateOnly? to) = (q.KitchenId, q.SeasonId, q.MealId, q.From, q.To);
        List<OperationalPlan> plans = await db.OperationalPlans.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(p => p.MissedQty > 0 && (kitchen == null || p.KitchenId == kitchen) && (season == null || p.SeasonId == season) && (meal == null || p.MealId == meal)
                && (from == null || p.ToDate >= from) && (to == null || p.FromDate <= to))
            .OrderByDescending(p => p.EndedOn).ThenBy(p => p.Number).ThenBy(p => p.Id).ToListAsync(ct);
        Dictionary<Guid, int> actual = await PlanEvaluator.ActualAsync(db, [.. plans.Select(p => p.Id)], ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, plans.Select(p => p.MealId), ct);
        List<MissedReportRow> rows = [.. plans.Select(p => new MissedReportRow(
            p.Id, p.Number, p.NameAr, p.SeasonId, p.MealId, meals.GetValueOrDefault(p.MealId), p.FromDate, p.ToDate, p.EndedOn, p.PlannedQty,
            actual.GetValueOrDefault(p.Id), p.MissedQty ?? 0, PlanFigures.ReasonKey(p), p.MissedReasonText))];
        return Result.Success<IReadOnlyList<MissedReportRow>>(rows.ToPagedList(q.Page, q.PageSize));
    }
}

/// <summary>RP-4: the meal-plan target history and the operational-plan status history, newest first.</summary>
internal sealed class GetPlanningHistoryReportHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetPlanningHistoryReportQuery, IReadOnlyList<PlanningHistoryRow>>
{
    public async Task<Result<IReadOnlyList<PlanningHistoryRow>>> HandleAsync(GetPlanningHistoryReportQuery q, CancellationToken ct = default)
    {
        (Guid? kitchen, Guid? season, Guid? meal) = (q.KitchenId, q.SeasonId, q.MealId);
        DateTime? fromUtc = q.From is { } f ? OrganizationCalendar.LocalDayStartUtc(f) : null;
        DateTime? toUtc = q.To is { } t ? OrganizationCalendar.LocalDayStartUtc(t.AddDays(1)) : null;

        var mealPlans = await db.SeasonMealPlans.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(m => (kitchen == null || m.KitchenId == kitchen) && (season == null || m.SeasonId == season) && (meal == null || m.MealId == meal))
            .Join(db.SeasonMealPlanHistory.Where(h => (fromUtc == null || h.AtUtc >= fromUtc) && (toUtc == null || h.AtUtc < toUtc)), m => m.Id, h => h.MealPlanId,
                (m, h) => new { h.Id, m.MealId, MealPlanId = m.Id, h.AtUtc, h.EmployeeId, h.Action, h.OldTarget, h.NewTarget, h.Reason })
            .ToListAsync(ct);
        var plans = await db.OperationalPlans.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(p => (kitchen == null || p.KitchenId == kitchen) && (season == null || p.SeasonId == season) && (meal == null || p.MealId == meal))
            .Join(db.OperationalPlanHistory.Where(h => (fromUtc == null || h.AtUtc >= fromUtc) && (toUtc == null || h.AtUtc < toUtc)), p => p.Id, h => h.PlanId,
                (p, h) => new { h.Id, p.MealId, PlanId = p.Id, p.Number, h.AtUtc, h.EmployeeId, h.FromStatus, h.ToStatus, h.Note })
            .ToListAsync(ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, mealPlans.Select(m => m.MealId).Concat(plans.Select(p => p.MealId)), ct);

        List<(Guid Id, PlanningHistoryRow Row)> all =
        [
            .. mealPlans.Select(m => (m.Id, new PlanningHistoryRow(
                "MealPlan", m.MealPlanId, null, m.MealId, meals.GetValueOrDefault(m.MealId), m.AtUtc, m.EmployeeId, m.Action, null, null, m.OldTarget, m.NewTarget, m.Reason))),
            .. plans.Select(p => (p.Id, new PlanningHistoryRow(
                "OperationalPlan", p.PlanId, p.Number, p.MealId, meals.GetValueOrDefault(p.MealId), p.AtUtc, p.EmployeeId, "StatusChanged",
                p.FromStatus?.ToString(), p.ToStatus.ToString(), null, null, p.Note))),
        ];
        List<PlanningHistoryRow> rows = [.. all.OrderByDescending(x => x.Row.AtUtc).ThenBy(x => x.Id).Select(x => x.Row)];
        return Result.Success<IReadOnlyList<PlanningHistoryRow>>(rows.ToPagedList(q.Page, q.PageSize));
    }
}

// ---------------------------------------------------------------- RP-5 / RP-6 / RP-7 / RP-13 / RP-14 (lines)

/// <summary>The per-line money of RP-5 / RP-13 / RP-14 - the same figures as the line card (§9.1): actual = Σ run costs, waste =
/// Σ wasted values, extras / overhead extras = the consumed value of the lines' extra items. KPW: <see cref="Actual"/> = materials (Σ run
/// costs) + the line's «تكاليف أخرى» (<see cref="Production.LineOtherCosts"/>).</summary>
internal sealed record LineMoney(Guid LineId, decimal Actual, decimal Waste, decimal Extras, decimal Overhead, decimal Materials, decimal Other);

internal static class LineMoneyReader
{
#pragma warning disable AMS0002 // runs / movements / ingredients of lines the caller already read through ApplyKitchenScope
    public static async Task<Dictionary<Guid, LineMoney>> ReadAsync(KitchenDbContext db, IReadOnlyCollection<Guid> lineIds, CancellationToken ct)
    {
        if (lineIds.Count == 0)
        {
            return [];
        }

        var runs = await db.ProductionRuns.AsNoTracking().Where(r => lineIds.Contains(r.LineId))
            .GroupBy(r => r.LineId).Select(g => new { LineId = g.Key, Cost = g.Sum(r => r.Cost) }).ToListAsync(ct);
        var values = await db.LineMaterialMovements.AsNoTracking()
            .Where(m => lineIds.Contains(m.LineId) && (m.Kind == LineMaterialKind.Consumed || m.Kind == LineMaterialKind.Wasted))
            .GroupBy(m => new { m.LineId, m.ItemId, m.Kind }).Select(g => new { g.Key.LineId, g.Key.ItemId, g.Key.Kind, Value = g.Sum(m => m.Value) }).ToListAsync(ct);
        var extraRows = await db.ProductionLineIngredients.AsNoTracking().Where(i => lineIds.Contains(i.LineId))
            .Select(i => new { i.LineId, i.ItemId, i.IsExtra, i.ChargeToOverhead }).ToListAsync(ct);
        var extraItems = extraRows.GroupBy(i => (i.LineId, i.ItemId))
            .Where(g => g.All(i => i.IsExtra)).ToDictionary(g => g.Key, g => g.All(i => i.ChargeToOverhead));

        Dictionary<Guid, decimal> other = await Production.LineOtherCosts.ReadAsync(db, lineIds, ct);

        // KZ review: lookups by line (was a scan of every row per line).
        var costByLine = runs.ToDictionary(r => r.LineId, r => r.Cost);
        var valuesByLine = values.ToLookup(v => v.LineId);
        return lineIds.ToDictionary(id => id, id =>
        {
            var consumed = valuesByLine[id].Where(v => v.Kind == LineMaterialKind.Consumed).ToList();
            decimal materials = costByLine.GetValueOrDefault(id);
            decimal others = other.GetValueOrDefault(id);
            return new LineMoney(
                id,
                materials + others,
                decimal.Round(valuesByLine[id].Where(v => v.Kind == LineMaterialKind.Wasted).Sum(v => v.Value), 2),
                decimal.Round(consumed.Where(v => extraItems.TryGetValue((id, v.ItemId), out bool overhead) && !overhead).Sum(v => v.Value), 2),
                decimal.Round(consumed.Where(v => extraItems.TryGetValue((id, v.ItemId), out bool overhead) && overhead).Sum(v => v.Value), 2),
                materials,
                others);
        });
    }
#pragma warning restore AMS0002

    public static decimal? PerServing(decimal actual, int produced) => produced == 0 ? null : decimal.Round(actual / produced, 4);
}

/// <summary>RP-5: estimated vs actual per line, waste, extras, overhead extras and the cost-per-serving variance.</summary>
internal sealed class GetProductionCostReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser)
    : IQueryHandler<GetProductionCostReportQuery, IReadOnlyList<ProductionCostRow>>
{
    public async Task<Result<IReadOnlyList<ProductionCostRow>>> HandleAsync(GetProductionCostReportQuery q, CancellationToken ct = default)
    {
        List<ProductionLine> lines = await ReportFilters.Lines(db, kitchenContext, q).Where(l => l.Status != ProductionLineStatus.Cancelled)
            .OrderBy(l => l.PlannedDate).ThenBy(l => l.Number).ThenBy(l => l.Id).ToListAsync(ct);
        Dictionary<Guid, LineMoney> money = await LineMoneyReader.ReadAsync(db, [.. lines.Select(l => l.Id)], ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, lines.Select(l => l.MealId), ct);
        bool cost = currentUser.HasPermission(KitchenPermissions.Costing.View);
        List<ProductionCostRow> rows = [.. lines.Select(l =>
        {
            LineMoney m = money[l.Id];
            decimal? per = LineMoneyReader.PerServing(m.Actual, l.ProducedServings);
            return new ProductionCostRow(
                l.Id, l.Number, l.SeasonId, l.MealId, meals.GetValueOrDefault(l.MealId), l.Status.ToString(), l.PlannedDate, l.PlannedServings, l.ProducedServings,
                ReportFilters.Money(cost, l.EstCost), ReportFilters.Money(cost, l.EstPerServing), ReportFilters.Money(cost, m.Actual), ReportFilters.Money(cost, per),
                ReportFilters.Money(cost, m.Waste), ReportFilters.Money(cost, m.Extras), ReportFilters.Money(cost, m.Overhead),
                ReportFilters.Money(cost, per is { } p && l.EstPerServing is { } e ? p - e : null),
                ReportFilters.Money(cost, m.Materials), ReportFilters.Money(cost, m.Other));
        })];
        return Result.Success<IReadOnlyList<ProductionCostRow>>(rows.ToPagedList(q.Page, q.PageSize));
    }
}

/// <summary>RP-6: the §12.3 balance of every line and material (the same <see cref="LineMaterials"/> figures as the card).</summary>
internal sealed class GetMaterialsReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock)
    : IQueryHandler<GetMaterialsReportQuery, IReadOnlyList<MaterialsReconciliationRow>>
{
    public async Task<Result<IReadOnlyList<MaterialsReconciliationRow>>> HandleAsync(GetMaterialsReportQuery q, CancellationToken ct = default)
    {
        var lines = await ReportFilters.Lines(db, kitchenContext, q).Where(l => l.Status != ProductionLineStatus.Cancelled || l.RunCount > 0)
            .Select(l => new { l.Id, l.Number, l.SeasonId, l.MealId, l.PlannedDate }).ToListAsync(ct);
        List<Guid> ids = [.. lines.Select(l => l.Id)];
        List<LineItemBalance> balances = await LineMaterials.BalancesAsync(db, ids, ct);
        var planned = (await LineMaterials.IngredientsAsync(db, ids, ct)).GroupBy(i => (i.LineId, i.ItemId)).ToDictionary(g => g.Key, g => g.Sum(i => i.PlannedTotal));
        HashSet<(Guid, Guid)> keys = [.. balances.Select(b => (b.LineId, b.ItemId)), .. planned.Keys];
        var items = (await stock.GetItemsAsync([.. keys.Select(k => k.Item2).Distinct()], ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, lines.Select(l => l.MealId), ct);
        var lineOf = lines.ToDictionary(l => l.Id);
        Dictionary<(Guid, Guid), LineItemBalance> byKey = balances.ToDictionary(b => (b.LineId, b.ItemId));

        List<MaterialsReconciliationRow> rows = [.. keys
            .Select(k =>
            {
                var l = lineOf[k.Item1];
                LineItemBalance b = byKey.GetValueOrDefault(k) ?? new LineItemBalance(k.Item1, k.Item2, 0, 0, 0, 0, 0, 0, 0);
                decimal received = b.Received - b.ReceiptCancelled;
                return (l.PlannedDate, l.Number, Row: new MaterialsReconciliationRow(
                    l.Id, l.Number, l.SeasonId, l.MealId, meals.GetValueOrDefault(l.MealId), k.Item2, items.GetValueOrDefault(k.Item2), planned.GetValueOrDefault(k),
                    received, b.FromShared, b.Returned, received + b.FromShared - b.Returned, b.Consumed, b.Wasted, b.Released, b.Retained));
            })
            .OrderBy(x => x.PlannedDate).ThenBy(x => x.Number, StringComparer.Ordinal).ThenBy(x => x.Row.ItemNameAr, StringComparer.Ordinal).ThenBy(x => x.Row.ItemId)
            .Select(x => x.Row)];
        return Result.Success<IReadOnlyList<MaterialsReconciliationRow>>(rows.ToPagedList(q.Page, q.PageSize));
    }
}

/// <summary>RP-7: dates, run hours, servings per hour and the delay of the first run against the planned date.</summary>
internal sealed class GetProductionTimeReportHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionTimeReportQuery, IReadOnlyList<ProductionTimeRow>>
{
    public async Task<Result<IReadOnlyList<ProductionTimeRow>>> HandleAsync(GetProductionTimeReportQuery q, CancellationToken ct = default)
    {
        List<ProductionLine> lines = await ReportFilters.Lines(db, kitchenContext, q).Where(l => l.Status != ProductionLineStatus.Cancelled)
            .OrderBy(l => l.PlannedDate).ThenBy(l => l.Number).ThenBy(l => l.Id).ToListAsync(ct);
        List<Guid> ids = [.. lines.Select(l => l.Id)];
        var spans = await db.ProductionRuns.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(r => ids.Contains(r.LineId)).Select(r => new { r.LineId, r.StartAtUtc, r.EndAtUtc }).ToListAsync(ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, lines.Select(l => l.MealId), ct);
        List<ProductionTimeRow> rows = [.. lines.Select(l =>
        {
            decimal hours = decimal.Round(spans.Where(s => s.LineId == l.Id).Sum(s => (decimal)(s.EndAtUtc - s.StartAtUtc).TotalHours), 2);
            int? delay = l.FirstRunAtUtc is { } first ? ReportFilters.LocalDate(first).DayNumber - l.PlannedDate.DayNumber : null;
            return new ProductionTimeRow(
                l.Id, l.Number, l.MealId, meals.GetValueOrDefault(l.MealId), l.Status.ToString(), l.PlannedDate, l.EstReadyDate, l.FirstRunAtUtc, l.LastRunAtUtc,
                l.RunCount, hours, l.ProducedServings, hours == 0 ? null : decimal.Round(l.ProducedServings / hours, 2), delay);
        })];
        return Result.Success<IReadOnlyList<ProductionTimeRow>>(rows.ToPagedList(q.Page, q.PageSize));
    }
}

/// <summary>RP-13: each request (filtered on RequestedOn) with its lines - planned vs produced, over / under, cost and waste.</summary>
internal sealed class GetRequestsReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser)
    : IQueryHandler<GetRequestsReportQuery, IReadOnlyList<RequestReportRow>>
{
    public async Task<Result<IReadOnlyList<RequestReportRow>>> HandleAsync(GetRequestsReportQuery q, CancellationToken ct = default)
    {
        (Guid? kitchen, Guid? season, Guid? meal, DateOnly? from, DateOnly? to) = (q.KitchenId, q.SeasonId, q.MealId, q.From, q.To);
        var requests = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(r => (kitchen == null || r.KitchenId == kitchen) && (season == null || r.SeasonId == season) && (from == null || r.RequestedOn >= from)
                && (to == null || r.RequestedOn <= to)
                && (meal == null || db.ProductionLines.Any(l => l.RequestId == r.Id && l.MealId == meal)))
            .OrderByDescending(r => r.RequestedOn).ThenByDescending(r => r.Number).ThenBy(r => r.Id)
            .Select(r => new { r.Id, r.Number, r.SeasonId, r.RequestedOn }).ToListAsync(ct);
        var page = PagedPage<Guid>.Of([.. requests.Select(r => r.Id)], q.Page, q.PageSize);
        List<Guid> pageIds = [.. page.Items];
        List<ProductionLine> lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => pageIds.Contains(l.RequestId))
            .OrderBy(l => l.PlannedDate).ThenBy(l => l.Number).ThenBy(l => l.Id).ToListAsync(ct);
        Dictionary<Guid, LineMoney> money = await LineMoneyReader.ReadAsync(db, [.. lines.Select(l => l.Id)], ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, lines.Select(l => l.MealId), ct);
        bool cost = currentUser.HasPermission(KitchenPermissions.Costing.View);

        List<RequestReportRow> rows = [.. requests.Where(r => pageIds.Contains(r.Id)).Select(r =>
        {
            List<ProductionLine> own = [.. lines.Where(l => l.RequestId == r.Id)];
            List<ProductionLine> live = [.. own.Where(l => l.Status != ProductionLineStatus.Cancelled)];
            decimal actual = live.Sum(l => money[l.Id].Actual);
            int produced = live.Sum(l => l.ProducedServings);
            int planned = live.Sum(l => l.PlannedServings);
            return new RequestReportRow(
                r.Id, r.Number, r.SeasonId, r.RequestedOn, ProductionRules.Derive([.. own.Select(l => (l.Status, l.RunCount))]).ToString(), planned, produced,
                produced - planned, ReportFilters.Money(cost, actual), ReportFilters.Money(cost, LineMoneyReader.PerServing(actual, produced)),
                ReportFilters.Money(cost, live.Sum(l => money[l.Id].Waste)),
                [.. own.Select(l => new RequestReportLine(
                    l.Id, l.Number, l.MealId, meals.GetValueOrDefault(l.MealId), l.Status.ToString(), l.PlannedDate, l.PlannedServings, l.ProducedServings,
                    l.ProducedServings - l.PlannedServings, l.FirstRunAtUtc, l.LastRunAtUtc,
                    ReportFilters.Money(cost, LineMoneyReader.PerServing(money[l.Id].Actual, l.ProducedServings)), ReportFilters.Money(cost, money[l.Id].Waste)))]);
        })];
        return Result.Success<IReadOnlyList<RequestReportRow>>(new PagedList<RequestReportRow>(rows, page.Total));
    }
}

/// <summary>RP-14: across closed lines (Produced / ClosedShort with production) per meal - min, servings-weighted average and max
/// cost per serving, against the lines' frozen recipe estimate (servings-weighted).</summary>
internal sealed class GetCostPerServingReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser)
    : IQueryHandler<GetCostPerServingReportQuery, IReadOnlyList<CostPerServingRow>>
{
    public async Task<Result<IReadOnlyList<CostPerServingRow>>> HandleAsync(GetCostPerServingReportQuery q, CancellationToken ct = default)
    {
        List<ProductionLine> lines = await ReportFilters.Lines(db, kitchenContext, q)
            .Where(l => (l.Status == ProductionLineStatus.Produced || l.Status == ProductionLineStatus.ClosedShort) && l.ProducedServings > 0).ToListAsync(ct);
        Dictionary<Guid, LineMoney> money = await LineMoneyReader.ReadAsync(db, [.. lines.Select(l => l.Id)], ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, lines.Select(l => l.MealId), ct);
        bool cost = currentUser.HasPermission(KitchenPermissions.Costing.View);
        List<CostPerServingRow> rows = [.. lines.GroupBy(l => l.MealId).Select(g =>
        {
            List<decimal> per = [.. g.Select(l => money[l.Id].Actual / l.ProducedServings)];
            int servings = g.Sum(l => l.ProducedServings);
            decimal average = decimal.Round(g.Sum(l => money[l.Id].Actual) / servings, 4);
            List<ProductionLine> estimated = [.. g.Where(l => l.EstPerServing is not null)];
            decimal? estimate = estimated.Count == 0 ? null
                : decimal.Round(estimated.Sum(l => l.EstPerServing!.Value * l.ProducedServings) / estimated.Sum(l => l.ProducedServings), 4);
            return new CostPerServingRow(
                g.Key, meals.GetValueOrDefault(g.Key), g.Count(), servings, ReportFilters.Money(cost, decimal.Round(per.Min(), 4)), ReportFilters.Money(cost, average),
                ReportFilters.Money(cost, decimal.Round(per.Max(), 4)), ReportFilters.Money(cost, estimate), ReportFilters.Money(cost, estimate is { } e ? average - e : null));
        }).OrderBy(r => r.MealNameAr, StringComparer.Ordinal).ThenBy(r => r.MealId)];
        return Result.Success<IReadOnlyList<CostPerServingRow>>(rows.ToPagedList(q.Page, q.PageSize));
    }
}

/// <summary>V5: the line transfers of the kitchen - sent, received and the transit loss at the dispatch rate («فاقد نقل»), one row
/// per transfer line, filtered on the request's NeededBy date.</summary>
internal sealed class GetTransfersReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetTransfersReportQuery, IReadOnlyList<TransferReportRow>>
{
    public async Task<Result<IReadOnlyList<TransferReportRow>>> HandleAsync(GetTransfersReportQuery q, CancellationToken ct = default)
    {
        (Guid? kitchen, Guid? season, Guid? meal, DateOnly? from, DateOnly? to) = (q.KitchenId, q.SeasonId, q.MealId, q.From, q.To);
        var requests = await db.MaterialRequests.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(r => r.TransferDocumentId != null && (kitchen == null || r.KitchenId == kitchen) && (season == null || r.SeasonId == season)
                && (from == null || r.NeededBy >= from) && (to == null || r.NeededBy <= to)
                && (meal == null || db.ProductionLines.Any(l => l.Id == r.LineId && l.MealId == meal)))
            .Select(r => new { r.Id, r.LineId, DocumentId = r.TransferDocumentId!.Value }).ToListAsync(ct);
        IReadOnlyList<KitchenDocInfo> docs = await stock.GetDocumentsAsync([.. requests.Select(r => r.DocumentId).Distinct()], ct);
        // KD-2: a shared transfer's lines each belong to the line whose request row they were created for.
        Dictionary<Guid, Guid?> lineOfDocLine = [];
        foreach ((Guid requestId, HashSet<Guid>? own) in await TransferLines.OwnLinesAsync(db, [.. requests.Select(r => r.Id)], ct))
        {
            foreach (Guid docLine in own)
            {
                lineOfDocLine[docLine] = requests.First(r => r.Id == requestId).LineId;
            }
        }

        List<Guid?> lineIds = [.. requests.Select(r => r.LineId).Distinct()];
        Dictionary<Guid, string> lineNumbers = await db.ProductionLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Number, ct);
        var items = (await stock.GetItemsAsync([.. docs.SelectMany(d => d.Lines).Select(l => l.ItemId).Distinct()], ct))
            .ToDictionary(i => i.ItemId, i => i.NameAr);
        bool cost = currentUser.HasPermission(KitchenPermissions.Costing.View);

        List<TransferReportRow> rows = [.. docs.OrderByDescending(d => d.SubmittedAtUtc).ThenBy(d => d.Number, StringComparer.Ordinal).SelectMany(d =>
        {
            Guid? docLine = requests.FirstOrDefault(r => r.DocumentId == d.DocumentId)?.LineId;
            return d.Lines.Select(TransferLines.Item).Select(i =>
            {
                Guid? lineId = lineOfDocLine.TryGetValue(i.DocumentLineId, out Guid? own) ? own : docLine;
                return new TransferReportRow(
                    d.DocumentId, d.Number, d.Status, lineId, lineId is { } li ? lineNumbers.GetValueOrDefault(li) : null, i.ItemId, items.GetValueOrDefault(i.ItemId),
                    i.SentQty, i.ReceivedQty, i.TransitLossQty, ReportFilters.Money(cost, i.TransitLossValue), d.ShortfallReason, d.ReceivedAtUtc);
            });
        })];
        return Result.Success<IReadOnlyList<TransferReportRow>>(rows.ToPagedList(q.Page, q.PageSize));
    }
}

/// <summary>A page of ids for a report that pages its parent rows before loading their children.</summary>
internal sealed record PagedPage<T>(IReadOnlyList<T> Items, int Total)
{
    public static PagedPage<T> Of(IReadOnlyList<T> all, int? page, int? pageSize) =>
        page is null ? new(all, all.Count) : new([.. all.Skip(page.Value * (pageSize ?? OptionalPaging.DefaultPageSize)).Take(pageSize ?? OptionalPaging.DefaultPageSize)], all.Count);
}

// ---------------------------------------------------------------- RP-8 / RP-9 (meals out)

/// <summary>RP-8: per meal (MB-8: produced = distributed + wasted + remaining), per destination / mode, per sponsor. Batches are
/// filtered on their production date, distributions on their planned date.</summary>
internal sealed class GetDistributionReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers)
    : IQueryHandler<GetDistributionReportQuery, DistributionReport>
{
    public async Task<Result<DistributionReport>> HandleAsync(GetDistributionReportQuery q, CancellationToken ct = default)
    {
        (Guid? kitchen, Guid? season, Guid? meal, DateOnly? from, DateOnly? to) = (q.KitchenId, q.SeasonId, q.MealId, q.From, q.To);
        DateTime? fromUtc = from is { } f ? OrganizationCalendar.LocalDayStartUtc(f) : null;
        DateTime? toUtc = to is { } t ? OrganizationCalendar.LocalDayStartUtc(t.AddDays(1)) : null;
        var batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(b => (kitchen == null || b.KitchenId == kitchen) && (season == null || b.SeasonId == season) && (meal == null || b.MealId == meal)
                && (fromUtc == null || b.ProducedAtUtc >= fromUtc) && (toUtc == null || b.ProducedAtUtc < toUtc))
            .Select(b => new
            {
                b.MealId,
                b.SponsorSupplierId,
                b.ProducedQty,
                b.RemainingQty,
                Wasted = db.MealWaste.Where(w => w.MealBatchId == b.Id).Sum(w => (int?)w.Quantity) ?? 0,
            })
            .ToListAsync(ct);

        var dist = await db.MealDistributions.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(d => d.Status != MealDistributionStatus.Cancelled && d.Status != MealDistributionStatus.Draft
                && (kitchen == null || d.KitchenId == kitchen) && (season == null || d.SeasonId == season) && (from == null || d.PlannedDate >= from)
                && (to == null || d.PlannedDate <= to))
            .Join(db.MealDistributionLines.Where(l => meal == null || l.MealId == meal), d => d.Id, l => l.DistributionId,
                (d, l) => new { d.Id, d.Mode, d.DestinationId, d.DestinationNameCopy, l.MealId, l.FamilyId, l.DispatchedQty, l.DeliveredQty })
            .ToListAsync(ct);
        List<Guid?> destIds = [.. dist.Select(d => d.DestinationId).Distinct()];
        var destinations = await db.DistributionDestinations.AsNoTracking().Where(d => destIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => new { d.NameAr, d.Type }, ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, batches.Select(b => b.MealId).Concat(dist.Select(d => d.MealId)), ct);
        Dictionary<Guid, string> sponsors = await Sponsors.NamesAsync(suppliers, batches.Select(b => b.SponsorSupplierId), ct);

        List<DistributionMealRow> byMeal = [.. batches.GroupBy(b => b.MealId).Select(g => new DistributionMealRow(
            g.Key, meals.GetValueOrDefault(g.Key), g.Sum(b => b.ProducedQty), g.Sum(b => b.ProducedQty - b.RemainingQty - b.Wasted), g.Sum(b => b.Wasted),
            g.Sum(b => b.RemainingQty))).OrderBy(r => r.MealNameAr, StringComparer.Ordinal).ThenBy(r => r.MealId)];
        List<DistributionDestinationRow> byDestination = [.. dist.GroupBy(d => (d.Mode, d.DestinationId, d.MealId)).Select(g =>
        {
            var dest = g.Key.DestinationId is { } id ? destinations.GetValueOrDefault(id) : null;
            return new DistributionDestinationRow(
                g.Key.Mode.ToString(), g.Key.DestinationId, dest?.NameAr ?? g.First().DestinationNameCopy, dest?.Type.ToString(), g.Key.MealId, meals.GetValueOrDefault(g.Key.MealId),
                g.Select(x => x.Id).Distinct().Count(), g.Sum(x => x.DispatchedQty), g.Sum(x => x.DeliveredQty ?? 0), g.Where(x => x.FamilyId != null).Select(x => x.FamilyId).Distinct().Count());
        }).OrderBy(r => r.Mode, StringComparer.Ordinal).ThenBy(r => r.DestinationNameAr, StringComparer.Ordinal).ThenBy(r => r.MealNameAr, StringComparer.Ordinal).ThenBy(r => r.MealId)];
        List<DistributionSponsorRow> bySponsor = [.. batches.GroupBy(b => (b.SponsorSupplierId, b.MealId)).Select(g => new DistributionSponsorRow(
            g.Key.SponsorSupplierId, Sponsors.Name(sponsors, g.Key.SponsorSupplierId), g.Key.MealId, meals.GetValueOrDefault(g.Key.MealId), g.Sum(b => b.ProducedQty),
            g.Sum(b => b.ProducedQty - b.RemainingQty - b.Wasted), g.Sum(b => b.Wasted)))
            .OrderBy(r => r.SponsorNameAr, StringComparer.Ordinal).ThenBy(r => r.MealNameAr, StringComparer.Ordinal).ThenBy(r => r.MealId)];
        return new DistributionReport(byMeal, byDestination, bySponsor);
    }
}

/// <summary>RP-9: batches with servings left that expire within <c>withinHours</c> (default 24) or have expired, and the servings
/// written off as expired (value = servings × the batch's unit cost, redacted without Costing.View).</summary>
internal sealed class GetExpiryReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetExpiryReportQuery, ExpiryReport>
{
    public async Task<Result<ExpiryReport>> HandleAsync(GetExpiryReportQuery q, CancellationToken ct = default)
    {
        (Guid? kitchen, Guid? season, Guid? meal) = (q.KitchenId, q.SeasonId, q.MealId);
        int hours = q.WithinHours ?? 24;
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        DateTime until = now.AddHours(hours);
        bool cost = currentUser.HasPermission(KitchenPermissions.Costing.View);
        List<MealBatch> batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(b => b.RemainingQty > 0 && b.UseByUtc <= until && (kitchen == null || b.KitchenId == kitchen) && (season == null || b.SeasonId == season)
                && (meal == null || b.MealId == meal))
            .OrderBy(b => b.UseByUtc).ThenBy(b => b.Id).ToListAsync(ct);
        var losses = await db.MealWaste.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(w => w.Reason == MealWasteReason.Expired && (kitchen == null || w.KitchenId == kitchen) && (season == null || w.SeasonId == season))
            .Join(db.MealBatches.Where(b => meal == null || b.MealId == meal), w => w.MealBatchId, b => b.Id, (w, b) => new { b.MealId, w.Quantity, b.UnitCost, b.ProductionLineId })
            .ToListAsync(ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, batches.Select(b => b.MealId).Concat(losses.Select(l => l.MealId)), ct);
        // Owner (2026-12-03): a batch is valued at its full cost - materials + the line's other costs per serving.
        Dictionary<Guid, decimal> otherPer = cost
            ? await LineOtherCosts.PerProducedServingAsync(db, [.. batches.Select(b => b.ProductionLineId).Concat(losses.Select(l => l.ProductionLineId))], ct)
            : [];
        return new ExpiryReport(
            hours,
            [.. batches.Select(b => new ExpiryBatchRow(
                b.Id, b.Number, b.MealId, meals.GetValueOrDefault(b.MealId), b.ProductionLineId, b.ProducedQty, b.RemainingQty, b.UseByUtc, b.UseByUtc <= now,
                ReportFilters.Money(cost, LineOtherCosts.BatchUnitCost(b.UnitCost, otherPer.GetValueOrDefault(b.ProductionLineId)) is { } u ? decimal.Round(u * b.RemainingQty, 2) : null)))],
            [.. losses.GroupBy(l => l.MealId).Select(g => new ExpiryLossRow(
                g.Key, meals.GetValueOrDefault(g.Key), g.Sum(l => l.Quantity), ReportFilters.Money(cost, decimal.Round(g.Sum(l => (LineOtherCosts.BatchUnitCost(l.UnitCost, otherPer.GetValueOrDefault(l.ProductionLineId)) ?? 0) * l.Quantity), 2))))
                .OrderBy(r => r.MealNameAr, StringComparer.Ordinal).ThenBy(r => r.MealId)]);
    }
}
