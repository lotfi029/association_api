using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Application.Features.Production;
using Kitchen.Application.Features.Reports;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Home;

internal sealed class GetKitchenReportsOverviewValidator : AbstractValidator<GetKitchenReportsOverviewQuery>
{
    public GetKitchenReportsOverviewValidator()
    {
        RuleFor(x => x.GroupBy).Must(g => g is null || KitchenHomePeriod.Units.Contains(g))
            .WithMessage("التجميع يجب أن يكون يومًا أو أسبوعًا أو شهرًا أو سنة.");
        RuleFor(x => x).Must(x => x.From is null || x.To is null || x.From <= x.To)
            .WithMessage("تاريخ البداية يجب ألا يكون بعد تاريخ النهاية.");
        RuleFor(x => x).Must(x => x.From is null || x.To is null || x.To.Value.DayNumber - x.From.Value.DayNumber < KitchenHomePeriod.MaxDays)
            .WithMessage("الفترة لا تزيد عن 3 سنوات.");
    }
}

/// <summary>KDR (2026-12-11): «تقارير المطبخ». The shared figures (KPIs, lines by status, ready meals, recipients, the per-period sums)
/// come from the home handler, so the two pages never disagree; this handler adds the notes, late lines, cost parts, lines over their
/// estimate, materials, purchases and meals. Cost per meal has ONE definition: meal batches by production date through
/// <see cref="LineOtherCosts.BatchUnitCost"/> (review fix 3). The value of wasted meals, the value of the store now and the sponsors
/// are read through the handlers of the meal-waste, store-stock and production period reports, so they are those reports' own
/// figures. Set-based: a fixed number of queries whatever the period (the store: two per kitchen warehouse).</summary>
internal sealed class GetKitchenReportsOverviewHandler(
    IQueryHandler<GetKitchenHomeQuery, KitchenHome> homeHandler, KitchenDbContext db,
    ICurrentUser currentUser, TimeProvider time, IProductDirectory products, IUnitCostEstimator estimator,
    IPurchaseOrderDirectory purchaseOrders,
    IQueryHandler<GetMealWasteReportQuery, IReadOnlyList<MealWasteReportRow>> mealWasteReport,
    IQueryHandler<GetStoreStockReportQuery, IReadOnlyList<StoreStockReportRow>> storeStockReport,
    IQueryHandler<GetProductionPeriodReportQuery, ProductionPeriodReport> productionReport)
    : IQueryHandler<GetKitchenReportsOverviewQuery, KitchenReportsOverview>
{
    private const int MaxRows = 10;
    private const int MaxLate = 20;
    private const int MaxNotes = 5;
    private const decimal CostRisePercent = 10;

    public async Task<Result<KitchenReportsOverview>> HandleAsync(GetKitchenReportsOverviewQuery query, CancellationToken ct = default)
    {
        Result<KitchenHome> read = await homeHandler.HandleAsync(new GetKitchenHomeQuery(query.From, query.To, query.GroupBy), ct);
        if (read.IsFailure)
        {
            return read.Error;
        }

        KitchenHome home = read.Value!;
        DateOnly from = home.From, to = home.To, today = OrganizationCalendar.Today(time);
        int length = to.DayNumber - from.DayNumber + 1;
        DateOnly prevFrom = from.AddDays(-length), prevTo = from.AddDays(-1);
        DateTime fromUtc = OrganizationCalendar.LocalDayStartUtc(from), toUtc = OrganizationCalendar.LocalDayStartUtc(to.AddDays(1));
        DateTime now = time.GetUtcNow().UtcDateTime;
        KitchenNumbers numbers = await KitchenNumbers.ReadAsync(db, ct);
        bool cost = currentUser.HasPermission(KitchenPermissions.Costing.View);

        List<KitchenReportPeriod> periods = [.. home.Series.Select(b => new KitchenReportPeriod(
            b.From, b.To, IsPartial(b.From, b.To, home.GroupBy), b.Planned, b.Produced, b.Distributed, b.CostPerServing))];

        IQueryable<ProductionLine> lines = db.ProductionLines.AsNoTracking();
        KitchenReportProduction production = await ProductionAsync(home, lines, today, ct);

        List<Guid> periodLineIds = await lines
            .Where(l => l.PlannedDate >= from && l.PlannedDate <= to && l.Status != ProductionLineStatus.Cancelled)
            .Select(l => l.Id).ToListAsync(ct);
        KitchenReportCost? costSection = cost ? await CostAsync(home, lines, periodLineIds, ct) : null;

        // The money of these two is all the overview takes from them, so a caller who may not see it costs no read.
        decimal? wastedValue = null, storeValue = null;
        if (cost)
        {
            Result<IReadOnlyList<MealWasteReportRow>> waste = await mealWasteReport.HandleAsync(new GetMealWasteReportQuery(null, null, from, to), ct);
            if (waste.IsFailure)
            {
                return waste.Error;
            }

            Result<IReadOnlyList<StoreStockReportRow>> store = await storeStockReport.HandleAsync(new GetStoreStockReportQuery(null, null, null, null), ct);
            if (store.IsFailure)
            {
                return store.Error;
            }

            wastedValue = waste.Value!.Sum(r => r.Value ?? 0);
            storeValue = store.Value!.Sum(r => r.Value ?? 0);
        }

        // The report hides its own money without Costing.View; the counts and names stay.
        Result<ProductionPeriodReport> byPeriod = await productionReport.HandleAsync(new GetProductionPeriodReportQuery(from, to, null), ct);
        if (byPeriod.IsFailure)
        {
            return byPeriod.Error;
        }

        List<KitchenReportSponsor> sponsors = [.. byPeriod.Value!.Sponsors.Select(s => new KitchenReportSponsor(
            s.SupplierId, s.SupplierNameAr, s.Lines, s.Produced, s.Cost))];

        KitchenReportMaterials materials = await MaterialsAsync(lines, fromUtc, toUtc, cost, storeValue, ct);
        KitchenReportPurchases purchases = await PurchasesAsync(fromUtc, toUtc, now, cost, ct);
        KitchenReportMeals meals = await MealsAsync(home, numbers, fromUtc, toUtc, from, to, now, wastedValue, ct);

        List<KitchenReportNote> notes = Notes(production, meals, purchases, costSection, numbers);
        return new KitchenReportsOverview(from, to, home.GroupBy, prevFrom, prevTo, home, notes, periods, production, costSection,
            materials, purchases, meals, sponsors);
    }

    /// <summary>Review fix 5: a row is partial when the period starts or ends inside its unit.</summary>
    internal static bool IsPartial(DateOnly a, DateOnly b, string groupBy) => groupBy switch
    {
        "day" => false,
        "week" => a.DayOfWeek != DayOfWeek.Saturday || b.DayOfWeek != DayOfWeek.Friday,
        "month" => a.Day != 1 || b.AddDays(1).Day != 1,
        _ => a.DayOfYear != 1 || b.Month != 12 || b.Day != 31,
    };

    private async Task<KitchenReportProduction> ProductionAsync(KitchenHome home, IQueryable<ProductionLine> lines, DateOnly today, CancellationToken ct)
    {
        var late = await lines
            .Where(l => l.PlannedDate < today && l.Status != ProductionLineStatus.Produced && l.Status != ProductionLineStatus.ClosedShort
                && l.Status != ProductionLineStatus.Cancelled)
            .OrderBy(l => l.PlannedDate).ThenBy(l => l.Number)
            .Select(l => new { l.Id, l.Number, l.NameAr, l.MealId, l.PlannedDate, l.Status, l.PlannedServings, l.ProducedServings })
            .ToListAsync(ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, late.Take(MaxLate).Where(l => l.NameAr is null).Select(l => l.MealId), ct);

        int planned = (int)home.Kpis.PlannedInPeriod.Value;
        int produced = (int)home.Kpis.ProducedInPeriod.Value;
        int distributed = (int)home.Kpis.DistributedInPeriod.Value;
        return new KitchenReportProduction(
            planned, produced, Percent(produced, planned), distributed, Percent(distributed, produced), late.Count,
            [.. late.Take(MaxLate).Select(l => new KitchenReportLateLine(
                l.Id, l.Number, l.NameAr ?? meals.GetValueOrDefault(l.MealId), l.PlannedDate, LineStatusView.Display(l.Status).ToString(),
                l.PlannedServings, l.ProducedServings, today.DayNumber - l.PlannedDate.DayNumber))]);
    }

    private async Task<KitchenReportCost> CostAsync(KitchenHome home, IQueryable<ProductionLine> lines, List<Guid> lineIds, CancellationToken ct)
    {
        Dictionary<Guid, LineMoney> money = await LineMoneyReader.ReadAsync(db, lineIds, ct);
        var others = await db.LineOtherCosts.AsNoTracking()
            .Where(c => lineIds.Contains(c.LineId) && c.RemovedAtUtc == null)
            .Select(c => new { c.NameAr, c.Total }).ToListAsync(ct);

        decimal extras = money.Values.Sum(m => m.Extras);
        decimal recipe = Math.Max(0, money.Values.Sum(m => m.Materials) - extras);
        decimal labour = others.Where(c => IsLabour(c.NameAr)).Sum(c => c.Total);
        decimal gas = others.Where(c => !IsLabour(c.NameAr) && c.NameAr.Contains("غاز", StringComparison.Ordinal)).Sum(c => c.Total);
        decimal other = others.Sum(c => c.Total) - labour - gas;
        decimal total = recipe + extras + labour + gas + other;
        List<KitchenReportCostPart> parts = [.. new[] { ("Recipe", recipe), ("Extras", extras), ("Labour", labour), ("Gas", gas), ("Other", other) }
            .Select(p => new KitchenReportCostPart(p.Item1, KitchenLabels.CostPart(p.Item1), decimal.Round(p.Item2, 2),
                total > 0 ? decimal.Round(p.Item2 * 100 / total, 1) : null))];

        var produced = await lines.Where(l => lineIds.Contains(l.Id) && l.ProducedServings > 0)
            .Select(l => new { l.Id, l.Number, l.NameAr, l.MealId, l.Status, l.PlannedServings, l.ProducedServings, l.EstCost })
            .ToListAsync(ct);
        List<(Guid Id, string Number, string? Name, Guid Meal, decimal Est, decimal Act, bool Partial)> over = [];
        foreach (var l in produced)
        {
            LineMoney m = money[l.Id];
            if (l.EstCost is not { } est || l.PlannedServings <= 0)
            {
                continue;
            }

            decimal estimated = (est + m.Other) / l.PlannedServings;
            (decimal? actual, bool estimatedOnly) = LineOtherCosts.PerServing(m.Materials, m.Other, l.ProducedServings, l.EstCost, l.PlannedServings);
            if (actual is { } a && !estimatedOnly && estimated > 0 && a > estimated)
            {
                over.Add((l.Id, l.Number, l.NameAr, l.MealId, estimated, a,
                    l.Status is not (ProductionLineStatus.Produced or ProductionLineStatus.ClosedShort)));
            }
        }

        var shown = over.OrderByDescending(x => (x.Act - x.Est) / x.Est).ThenBy(x => x.Number, StringComparer.Ordinal).Take(MaxRows).ToList();
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, shown.Where(x => x.Name is null).Select(x => x.Meal), ct);

        decimal? perMeal = home.Kpis.CostPerServing?.Value;
        decimal? previous = home.Kpis.CostPerServing?.Previous;
        return new KitchenReportCost(
            perMeal, previous, home.Kpis.CostPerServing?.ChangePercent, home.MealCostTarget, decimal.Round(total, 2), parts,
            [.. shown.Select(x => new KitchenReportOverEstimate(
                x.Id, x.Number, x.Name ?? meals.GetValueOrDefault(x.Meal), decimal.Round(x.Est, 2), decimal.Round(x.Act, 2),
                decimal.Round((x.Act - x.Est) * 100 / x.Est, 1), x.Partial))]);
    }

    private static bool IsLabour(string name) =>
        name.Contains("عمال", StringComparison.Ordinal) || name.Contains("أجور", StringComparison.Ordinal) || name.Contains("اجور", StringComparison.Ordinal);

    private async Task<KitchenReportMaterials> MaterialsAsync(IQueryable<ProductionLine> lines, DateTime fromUtc, DateTime toUtc, bool cost, decimal? storeValue, CancellationToken ct)
    {
        IQueryable<LineMaterialMovement> moves = db.LineMaterialMovements.AsNoTracking()
            .Where(m => m.AtUtc >= fromUtc && m.AtUtc < toUtc && lines.Any(l => l.Id == m.LineId));
        var consumed = await moves.Where(m => m.Kind == LineMaterialKind.Consumed)
            .Select(m => new { m.ItemId, m.LineId, m.Qty, m.Value }).ToListAsync(ct);
        var wasted = await moves.Where(m => m.Kind == LineMaterialKind.Wasted).Select(m => new { m.Qty, m.Value }).ToListAsync(ct);

        var top = consumed.GroupBy(m => m.ItemId)
            .Select(g => new { ItemId = g.Key, Qty = g.Sum(m => Math.Abs(m.Qty)), Value = g.Sum(m => Math.Abs(m.Value)), Lines = g.Select(m => m.LineId).Distinct().Count() })
            .OrderByDescending(x => x.Value).ThenByDescending(x => x.Qty).ThenBy(x => x.ItemId).Take(MaxRows).ToList();

        var writeOffs = await db.MaterialWriteOffs.AsNoTracking()
            .Where(w => w.Status == DocumentStatus.Confirmed && w.ConfirmedAtUtc >= fromUtc && w.ConfirmedAtUtc < toUtc)
            .Select(w => new { w.Id, Value = db.MaterialWriteOffLines.Where(x => x.WriteOffId == w.Id).Sum(x => x.Value ?? 0) })
            .ToListAsync(ct);
        var returns = await db.KitchenReturns.AsNoTracking()
            .Where(r => r.Status == DocumentStatus.Confirmed && r.ConfirmedAtUtc >= fromUtc && r.ConfirmedAtUtc < toUtc)
            .Select(r => new { r.Id, Value = db.KitchenReturnLines.Where(x => x.ReturnId == r.Id).Sum(x => x.Value ?? 0) })
            .ToListAsync(ct);

        List<(Guid LineId, Guid ItemId, decimal Qty)> leftovers = await LineLeftovers.ReadAsync(db, lines, ct);
        var shownLeft = leftovers.OrderByDescending(x => x.Qty).Take(MaxRows).ToList();
        Dictionary<Guid, string> lineNumbers = shownLeft.Count == 0 ? [] : await lines
            .Where(l => shownLeft.Select(x => x.LineId).Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Number, ct);

        List<Guid> itemIds = [.. top.Select(x => x.ItemId).Concat(shownLeft.Select(x => x.ItemId)).Distinct()];
        Dictionary<Guid, ProductRef> names = itemIds.Count == 0 ? [] : (await products.GetAsync(itemIds, ct)).ToDictionary(p => p.Id);

        return new KitchenReportMaterials(
            [.. top.Select(x => new KitchenReportItem(x.ItemId, names.GetValueOrDefault(x.ItemId)?.NameAr, names.GetValueOrDefault(x.ItemId)?.UnitNameAr,
                decimal.Round(x.Qty, 3), ReportFilters.Money(cost, decimal.Round(x.Value, 2)), x.Lines))],
            ReportFilters.Money(cost, decimal.Round(consumed.Sum(m => Math.Abs(m.Value)), 2)),
            decimal.Round(wasted.Sum(m => Math.Abs(m.Qty)), 3), ReportFilters.Money(cost, decimal.Round(wasted.Sum(m => Math.Abs(m.Value)), 2)),
            writeOffs.Count, ReportFilters.Money(cost, decimal.Round(writeOffs.Sum(w => w.Value), 2)),
            returns.Count, ReportFilters.Money(cost, decimal.Round(returns.Sum(r => r.Value), 2)),
            leftovers.Select(x => x.LineId).Distinct().Count(),
            [.. shownLeft.Select(x => new KitchenReportLeftover(x.LineId, lineNumbers.GetValueOrDefault(x.LineId, "—"), x.ItemId,
                names.GetValueOrDefault(x.ItemId)?.NameAr, names.GetValueOrDefault(x.ItemId)?.UnitNameAr, decimal.Round(x.Qty, 3)))],
            storeValue);
    }

    private async Task<KitchenReportPurchases> PurchasesAsync(DateTime fromUtc, DateTime toUtc, DateTime now, bool cost, CancellationToken ct)
    {
        IReadOnlyList<PurchaseOrderRef> open = await purchaseOrders.ListOpenForKitchenAsync(ct);
        List<PurchaseOrderRef> shown = [.. open.OrderBy(p => p.Status == "Draft" ? 0 : 1).ThenBy(p => p.CreatedAtUtc).Take(MaxRows)];
        List<Guid> ids = [.. shown.Select(p => p.Id)];

        Dictionary<Guid, (Guid Id, string Number)> lineByPo = [];
        if (ids.Count > 0)
        {
            var lineOf = await (
                    from r in db.MaterialRequests.AsNoTracking()
                    join l in db.ProductionLines.AsNoTracking() on r.LineId equals l.Id
                    where r.PurchaseOrderId != null && ids.Contains(r.PurchaseOrderId.Value)
                    select new { Po = r.PurchaseOrderId!.Value, l.Id, l.Number })
                .ToListAsync(ct);
            lineByPo = lineOf.GroupBy(x => x.Po).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Number, StringComparer.Ordinal).Select(x => (x.Id, x.Number)).First());
        }

        Dictionary<Guid, decimal> remaining = [];
        if (cost && ids.Count > 0)
        {
            IReadOnlyList<PurchaseOrderItemTotal> totals = await purchaseOrders.GetItemTotalsAsync(ids, ct);
            IReadOnlyDictionary<Guid, UnitCostEstimate> estimates = await estimator.EstimateAsync([.. totals.Select(t => t.ItemId).Distinct()], ct);
            remaining = totals.GroupBy(t => t.PurchaseOrderId).ToDictionary(g => g.Key, g => decimal.Round(g.Sum(t =>
                Math.Max(0, t.Ordered - t.Received) * (estimates.GetValueOrDefault(t.ItemId)?.UnitCost ?? 0)), 2));
        }

        var received = await db.LineMaterialMovements.AsNoTracking()
            .Where(m => m.Kind == LineMaterialKind.Received && m.SourceType == "PurchaseOrder" && m.AtUtc >= fromUtc && m.AtUtc < toUtc)
            .Select(m => new { m.SourceId, m.Value }).ToListAsync(ct);

        return new KitchenReportPurchases(
            open.Count, open.Count(p => p.Status == "Draft"),
            [.. shown.Select(p =>
            {
                (Guid Id, string Number)? line = lineByPo.TryGetValue(p.Id, out (Guid Id, string Number) l) ? l : null;
                return new KitchenReportPurchaseOrder(
                    p.Id, p.Number, p.Status, KitchenLabels.PurchaseStatus(p.Status),
                    Math.Max(0, (int)(now - (p.CreatedAtUtc ?? now)).TotalDays), line?.Number,
                    cost && remaining.TryGetValue(p.Id, out decimal v) ? v : null, line?.Id);
            })],
            ReportFilters.Money(cost, decimal.Round(received.Sum(m => Math.Abs(m.Value)), 2)),
            received.Select(m => m.SourceId).Distinct().Count());
    }

    private async Task<KitchenReportMeals> MealsAsync(KitchenHome home, KitchenNumbers numbers, DateTime fromUtc, DateTime toUtc, DateOnly from, DateOnly to, DateTime now, decimal? wastedValue, CancellationToken ct)
    {
        int delivered = await db.MealDistributions.AsNoTracking()
            .CountAsync(d => d.Status == MealDistributionStatus.Delivered && d.ActualDate >= from && d.ActualDate <= to, ct);
        var ledger = await db.MealTransactions
            .Where(x => (x.TransactionType == MealTransactionType.Wasted || x.TransactionType == MealTransactionType.MovedToWarehouse)
                && x.TransactionDate >= fromUtc && x.TransactionDate < toUtc)
            .GroupBy(x => x.TransactionType).Select(g => new { g.Key, Qty = g.Sum(x => x.Quantity) }).ToListAsync(ct);

        DateTime until = now.AddHours(numbers.MealsExpiringHours);
        var batches = await db.MealBatches.AsNoTracking()
            .Where(b => b.RemainingQty > 0 && b.UseByUtc <= until)
            .OrderBy(b => b.UseByUtc).ThenBy(b => b.Number).Take(MaxRows)
            .Select(b => new { b.Id, b.Number, b.MealId, b.RemainingQty, b.UseByUtc }).ToListAsync(ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, batches.Select(b => b.MealId), ct);

        KitchenHomeReadyMeals ready = home.ReadyMeals;
        return new KitchenReportMeals(
            delivered, ready.OpenDistributions,
            (int)Math.Abs(ledger.Where(x => x.Key == MealTransactionType.Wasted).Sum(x => x.Qty)),
            (int)Math.Abs(ledger.Where(x => x.Key == MealTransactionType.MovedToWarehouse).Sum(x => x.Qty)),
            ready.ServingsOnHand, ready.ServingsExpiring, ready.ExpiredServings,
            [.. batches.Select(b => new KitchenReportBatch(b.Id, b.Number, meals.GetValueOrDefault(b.MealId), b.RemainingQty, b.UseByUtc, b.UseByUtc <= now, b.MealId))],
            wastedValue, numbers.MealsExpiringHours);
    }

    /// <summary>At most 5, Urgent first. Review fix 6: expired meals not written off are an urgent note.</summary>
    private static List<KitchenReportNote> Notes(KitchenReportProduction production, KitchenReportMeals meals, KitchenReportPurchases purchases, KitchenReportCost? cost, KitchenNumbers numbers)
    {
        List<KitchenReportNote> all = [];
        if (production.LateCount > 0)
        {
            all.Add(new("LateLines", "Urgent", F(KitchenLabels.NoteLateLines, production.LateCount), "lines"));
        }

        if (meals.ExpiredNotWrittenOff > 0)
        {
            all.Add(new("ExpiredMeals", "Urgent", F(KitchenLabels.NoteExpiredMeals, meals.ExpiredNotWrittenOff), "meals"));
        }

        int oldDrafts = purchases.Orders.Count(p => p.Status == "Draft" && KitchenOrders.WaitsTooLong(p.DaysOpen, numbers));
        if (oldDrafts > 0)
        {
            all.Add(new("DraftPurchases", "Follow", F(KitchenLabels.NoteDraftPurchases, oldDrafts, ArabicCount.Days(numbers.DraftOrderDays)), "purchases"));
        }

        if (cost?.PerMeal is { } perMeal)
        {
            if (cost.Target is > 0 && perMeal > cost.Target.Value)
            {
                decimal t = cost.Target.Value;
                all.Add(new("CostAboveTarget", "Follow", F(KitchenLabels.NoteCostAboveTarget, N(perMeal), N(t), N(decimal.Round((perMeal - t) * 100 / t, 1))), "costs"));
            }
            else if (cost.ChangePercent is > CostRisePercent)
            {
                all.Add(new("CostUp", "Follow", F(KitchenLabels.NoteCostUp, N(cost.ChangePercent.Value)), "costs"));
            }
        }

        if (meals.Expiring > 0)
        {
            all.Add(new("MealsExpiring", "Info", F(KitchenLabels.NoteMealsExpiring, meals.Expiring, KitchenLabels.Hours(meals.ExpiringHours)), "meals"));
        }

        if (cost?.OverEstimate.Count > 0)
        {
            all.Add(new("OverEstimate", "Info", F(KitchenLabels.NoteOverEstimate, cost.OverEstimate.Count), "costs"));
        }

        return [.. all.Take(MaxNotes)];
    }

    private static decimal? Percent(int part, int whole) => whole > 0 ? decimal.Round(part * 100m / whole, 1) : null;

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);

    private static string N(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
