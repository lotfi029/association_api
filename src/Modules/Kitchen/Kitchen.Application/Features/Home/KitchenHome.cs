using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Production;
using Kitchen.Application.Features.Reports;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Home;

/// <summary>KH: <c>GET /api/kitchen/home?kitchenId&amp;date</c> - the kitchen home. A named kitchen must be in the caller's scope (404).
/// The "today" figures are for <c>date</c> (default today, a future date is read as today); stock figures (meals on hand, expiring)
/// are as of now. Money (cost per serving, meal cost, pledges, the fund) is null without Kitchen.Costing.View; the fund and the
/// season need a named kitchen. Produced servings are the runs' servings by their end time (KPW's finish still writes one run).</summary>
internal sealed class GetKitchenHomeHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time, IKitchenStockPosting stock,
    IKitchenFundReader funds, IKitchenExtraSettingsReader settings) : IQueryHandler<GetKitchenHomeQuery, KitchenHome>
{
    private const int CostWeeks = 8;
    private const int SpendAverageDays = 14;

    public async Task<Result<KitchenHome>> HandleAsync(GetKitchenHomeQuery query, CancellationToken ct = default)
    {
        Guid? kitchen = query.KitchenId;
        if (kitchen is { } named)
        {
            Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, named, ct);
            if (scope.IsFailure)
            {
                return scope.Error;
            }
        }

        DateOnly today = OrganizationCalendar.Today(time);
        DateOnly date = query.Date is { } d && d < today ? d : today;
        DateTime now = time.GetUtcNow().UtcDateTime;
        bool cost = currentUser.HasPermission(KitchenPermissions.Costing.View);

        KitchenDashboard dashboard = await KitchenDashboardBuilder.BuildAsync(db, kitchenContext, cost, kitchen, date, now, ct);
        KitchenHomeSettings config = await settings.GetHomeAsync(ct);

        var activeSeasons = await db.Seasons.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(s => s.Status == SeasonStatus.Active && (kitchen == null || s.KitchenId == kitchen))
            .Select(s => new { s.Id, s.NameAr, s.StartDate, s.EndDate }).ToListAsync(ct);
        List<Guid> seasonIds = [.. activeSeasons.Select(s => s.Id)];

        // The 14 days ending on the date: the chart shows the last 7, the KPIs compare with the same day a week earlier.
        DateOnly first = date.AddDays(-13);
        DateTime fromUtc = OrganizationCalendar.LocalDayStartUtc(first);
        DateTime toUtc = OrganizationCalendar.LocalDayStartUtc(date.AddDays(1));
        Dictionary<DateOnly, int> planned = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(l => (kitchen == null || l.KitchenId == kitchen) && l.PlannedDate >= first && l.PlannedDate <= date && l.Status != ProductionLineStatus.Cancelled)
            .GroupBy(l => l.PlannedDate).Select(g => new { g.Key, Servings = g.Sum(l => l.PlannedServings) })
            .ToDictionaryAsync(g => g.Key, g => g.Servings, ct);
        var runs = await db.ProductionRuns.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(r => (kitchen == null || r.KitchenId == kitchen) && r.EndAtUtc >= fromUtc && r.EndAtUtc < toUtc)
            .Select(r => new { r.EndAtUtc, r.Servings }).ToListAsync(ct);
        var produced = runs.GroupBy(r => OrganizationCalendar.ToLocalDate(r.EndAtUtc)).ToDictionary(g => g.Key, g => g.Sum(r => r.Servings));
        var distributedRows = await db.MealTransactions.ApplyKitchenScope(db, kitchenContext)
            .Where(t => t.TransactionType == MealTransactionType.Distributed && t.TransactionDate >= fromUtc && t.TransactionDate < toUtc
                && (kitchen == null || db.MealBatches.Any(b => b.Id == t.MealBatchId && b.KitchenId == kitchen)))
            .Select(t => new { t.TransactionDate, t.Quantity }).ToListAsync(ct);
        var distributed = distributedRows.GroupBy(t => OrganizationCalendar.ToLocalDate(t.TransactionDate))
            .ToDictionary(g => g.Key, g => (int)Math.Max(0, -g.Sum(t => t.Quantity)));

        List<KitchenHomeDay> daily = [.. Enumerable.Range(0, 7).Select(i => date.AddDays(i - 6))
            .Select(day => new KitchenHomeDay(day, planned.GetValueOrDefault(day), produced.GetValueOrDefault(day), distributed.GetValueOrDefault(day)))];
        DateOnly weekAgo = date.AddDays(-7);

        // The season figure a week ago = today's minus what the season's runs produced since then.
        DateTime seasonCutoff = OrganizationCalendar.LocalDayStartUtc(date.AddDays(-6));
        var seasonRunsSince = await db.ProductionRuns.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(r => seasonIds.Contains(r.SeasonId) && r.EndAtUtc >= seasonCutoff)
            .GroupBy(_ => 1).Select(g => new { Servings = g.Sum(r => r.Servings), Cost = g.Sum(r => r.Cost) }).FirstOrDefaultAsync(ct);
        int seasonProduced = dashboard.ProducedThisSeason;
        int seasonProducedBefore = Math.Max(0, seasonProduced - (seasonRunsSince?.Servings ?? 0));

        KitchenHomeKpi? costPerServing = null;
        if (cost && dashboard.CostThisSeason is { } runCost)
        {
            List<Guid> seasonLines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
                .Where(l => seasonIds.Contains(l.SeasonId)).Select(l => l.Id).ToListAsync(ct);
            decimal other = (await LineOtherCosts.ReadAsync(db, seasonLines, ct)).Values.Sum();
            decimal? value = seasonProduced > 0 ? decimal.Round((runCost + other) / seasonProduced, 2) : null;
            // A week ago: the runs finished before then, with the other costs at today's amount per produced serving.
            decimal? previous = seasonProducedBefore > 0 && seasonProduced > 0
                ? decimal.Round((runCost - (seasonRunsSince?.Cost ?? 0)) / seasonProducedBefore + other / seasonProduced, 2)
                : null;
            costPerServing = value is { } v ? Kpi(v, previous) : null;
        }

        int servingsExpiring = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(b => (kitchen == null || b.KitchenId == kitchen) && b.RemainingQty > 0 && b.UseByUtc > now && b.UseByUtc <= now.AddHours(24))
            .SumAsync(b => (int?)b.RemainingQty, ct) ?? 0;

        KitchenHomeKpis kpis = new(
            Kpi(dashboard.PlannedServingsToday, planned.GetValueOrDefault(weekAgo)),
            Kpi(dashboard.ProducedToday, produced.GetValueOrDefault(weekAgo)),
            Kpi(dashboard.DistributedServingsToday, distributed.GetValueOrDefault(weekAgo)),
            Kpi(seasonProduced, seasonProducedBefore),
            costPerServing, dashboard.ServingsOnHand, dashboard.BatchesExpiringIn24h);

        KitchenHomeSeason? season = null;
        var active = kitchen is null ? null : activeSeasons.FirstOrDefault();
        if (active is not null)
        {
            int total = active.EndDate.DayNumber - active.StartDate.DayNumber + 1;
            int elapsed = Math.Clamp(date.DayNumber - active.StartDate.DayNumber + 1, 0, Math.Max(total, 0));
            decimal? pledged = null;
            if (cost)
            {
                pledged = await db.SeasonSponsors.AsNoTracking().Where(s => s.SeasonId == active.Id).SumAsync(s => s.PledgedAmount, ct) ?? 0;
            }

            season = new KitchenHomeSeason(
                active.Id, active.NameAr, active.StartDate, active.EndDate, dashboard.PlannedThisSeason, seasonProduced,
                dashboard.PlannedThisSeason > 0 ? decimal.Round(seasonProduced * 100m / dashboard.PlannedThisSeason, 1) : null,
                elapsed, Math.Max(total, 0), total > 0 ? decimal.Round(elapsed * 100m / total, 1) : null, pledged);
        }

        KitchenHomeMealCost? mealCost = cost ? await MealCostAsync(kitchen, date, config.MealCostTarget, ct) : null;
        KitchenHomeFund? fund = cost && kitchen is { } k ? await FundAsync(db, stock, funds, k, active?.Id, active?.StartDate, date, config.FundWarnDays, ct) : null;

        List<KitchenHomeInsight> insights = HomeInsights.Build(kpis, season, mealCost, fund, dashboard.BatchesExpiringIn24h, servingsExpiring);
        return new KitchenHome(kitchen, date, dashboard, kpis, daily, season, mealCost, fund, insights);
    }

    private static KitchenHomeKpi Kpi(decimal value, decimal? previous) =>
        new(value, previous, previous is > 0 ? decimal.Round((value - previous.Value) * 100m / previous.Value, 1) : null);

    /// <summary>The cost of one meal per week: the batches produced that week, each at its stored materials unit cost + its line's
    /// other costs per produced serving (KMC), weighted by servings. Batches with no cost at all are left out of the average.</summary>
    private async Task<KitchenHomeMealCost> MealCostAsync(Guid? kitchen, DateOnly date, decimal? target, CancellationToken ct)
    {
        DateOnly first = date.AddDays(-(7 * CostWeeks) + 1);
        DateTime fromUtc = OrganizationCalendar.LocalDayStartUtc(first);
        DateTime toUtc = OrganizationCalendar.LocalDayStartUtc(date.AddDays(1));
        var batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(b => (kitchen == null || b.KitchenId == kitchen) && b.ProducedAtUtc >= fromUtc && b.ProducedAtUtc < toUtc)
            .Select(b => new { b.ProducedAtUtc, b.ProducedQty, b.UnitCost, b.ProductionLineId }).ToListAsync(ct);
        Dictionary<Guid, decimal> other = await LineOtherCosts.PerProducedServingAsync(db, [.. batches.Select(b => b.ProductionLineId).Distinct()], ct);

        List<KitchenHomeCostWeek> weeks = [];
        for (int w = 0; w < CostWeeks; w++)
        {
            DateOnly from = first.AddDays(7 * w);
            DateOnly to = from.AddDays(6);
            var inWeek = batches.Where(b => OrganizationCalendar.ToLocalDate(b.ProducedAtUtc) is var day && day >= from && day <= to)
                .Select(b => new { b.ProducedQty, Unit = LineOtherCosts.BatchUnitCost(b.UnitCost, other.GetValueOrDefault(b.ProductionLineId)) }).ToList();
            int costed = inWeek.Where(b => b.Unit is not null).Sum(b => b.ProducedQty);
            decimal? perServing = costed > 0 ? decimal.Round(inWeek.Where(b => b.Unit is not null).Sum(b => b.Unit!.Value * b.ProducedQty) / costed, 2) : null;
            weeks.Add(new KitchenHomeCostWeek(from, to, inWeek.Sum(b => b.ProducedQty), perServing));
        }

        return new KitchenHomeMealCost(weeks, target);
    }

    /// <summary>B9: the fund that pays the kitchen - its store's fund, else the Kitchen fund. Average daily spend = the last 14 days'
    /// spending ÷ 14; days of cover = balance ÷ that average.</summary>
    internal static async Task<KitchenHomeFund?> FundAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IKitchenFundReader funds, Guid kitchen, Guid? seasonId, DateOnly? seasonStart, DateOnly date, int warnDays, CancellationToken ct)
    {
        KitchenStoreInfo? store = await stock.GetStoreAsync(kitchen, ct);
        KitchenFundSnapshot? snapshot = await funds.GetFundAsync(store?.FundId, kitchen, seasonId, ct);
        if (snapshot is null)
        {
            return null;
        }

        DateOnly spendFrom = seasonStart is { } s && s <= date ? s : date.AddDays(-29);
        DateOnly averageFrom = date.AddDays(-(SpendAverageDays - 1));
        DateOnly readFrom = spendFrom < averageFrom ? spendFrom : averageFrom;
        IReadOnlyList<KitchenSpendDay> spend = await funds.GetSpendAsync(snapshot.FundId, kitchen, readFrom, date, ct);

        decimal average = decimal.Round(spend.Where(x => x.Date >= averageFrom).Sum(x => x.Amount) / SpendAverageDays, 2);
        decimal? cover = average > 0 ? decimal.Round(snapshot.Balance / average, 1) : null;
        bool low = snapshot.Balance <= 0 || cover < warnDays;

        List<Guid> costIds = [.. spend.Where(x => x.SourceKitchenCostId is not null).Select(x => x.SourceKitchenCostId!.Value).Distinct()];
        Dictionary<Guid, string> costNames = costIds.Count == 0 ? [] : await db.ProductionRequestOtherCosts.AsNoTracking()
            .Where(c => costIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.NameAr, ct);
        Dictionary<string, decimal> parts = new() { ["Materials"] = 0, ["Labour"] = 0, ["Gas"] = 0, ["Other"] = 0 };
        foreach (KitchenSpendDay x in spend.Where(x => x.Date >= spendFrom))
        {
            string kind = x.Kind switch
            {
                "Materials" => "Materials",
                "OtherCost" when x.SourceKitchenCostId is { } id => HomeInsights.CostBucket(costNames.GetValueOrDefault(id)),
                _ => "Other",
            };
            parts[kind] += x.Amount;
        }

        return new KitchenHomeFund(
            snapshot.FundId, snapshot.FundNameAr, snapshot.Balance, snapshot.PendingExpenses, snapshot.PendingCount, average, cover, warnDays, low,
            spendFrom, [.. parts.Select(p => new KitchenHomeSpendPart(p.Key, KitchenLabels.Spend(p.Key), decimal.Round(p.Value, 2)))]);
    }
}

/// <summary>KH: the home's sentences - at most 3, most severe first (Danger, Warning, Info, Good). Pure; numbers are Latin digits.</summary>
internal static class HomeInsights
{
    private const decimal SeasonGapPercent = 10;
    private const decimal ProductionChangePercent = 20;

    private static readonly string[] LabourWords = ["عمال", "أجر", "أجور", "عمالة", "رواتب"];

    /// <summary>A kitchen «تكلفة أخرى» goes to a spend bucket by its name: labour words → Labour, «غاز» → Gas, else Other.</summary>
    public static string CostBucket(string? name) =>
        name is null ? "Other"
        : LabourWords.Any(w => name.Contains(w, StringComparison.Ordinal)) ? "Labour"
        : name.Contains("غاز", StringComparison.Ordinal) ? "Gas"
        : "Other";

    public static List<KitchenHomeInsight> Build(
        KitchenHomeKpis kpis, KitchenHomeSeason? season, KitchenHomeMealCost? mealCost, KitchenHomeFund? fund, int batchesExpiring, int servingsExpiring)
    {
        List<KitchenHomeInsight> all = [];
        if (fund is not null)
        {
            if (fund.Balance <= 0)
            {
                all.Add(new("FundEmpty", "Danger", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightFundEmpty, N(fund.Balance)), "fund"));
            }
            else if (fund.Low && fund.DaysOfCover is { } cover)
            {
                all.Add(new("FundLow", "Danger", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightFundLow, N(cover), fund.WarnDays), "fund"));
            }
        }

        if (batchesExpiring > 0)
        {
            all.Add(new("Expiring", "Warning", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightExpiring, batchesExpiring, servingsExpiring), "meals"));
        }

        if (mealCost is { Target: { } target } && target > 0 && mealCost.Weeks.Count > 0 && mealCost.Weeks[^1].CostPerServing is { } week)
        {
            all.Add(week > target
                ? new("CostAbove", "Warning", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightCostAbove, N(week), N(target), N(decimal.Round((week - target) * 100 / target, 1))), "costs")
                : new("CostBelow", "Good", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightCostBelow, N(week), N(target)), "costs"));
        }

        if (season is { ProgressPercent: { } progress, TimePercent: { } timePercent })
        {
            if (timePercent - progress >= SeasonGapPercent)
            {
                all.Add(new("SeasonBehind", "Warning", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightSeasonBehind, N(progress), N(timePercent)), "lines"));
            }
            else if (progress - timePercent >= SeasonGapPercent)
            {
                all.Add(new("SeasonAhead", "Good", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightSeasonAhead, N(progress), N(timePercent)), "lines"));
            }
        }

        if (kpis.ProducedToday.ChangePercent is { } change)
        {
            if (change <= -ProductionChangePercent)
            {
                all.Add(new("ProductionDown", "Warning", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightProductionDown, N(-change)), "lines"));
            }
            else if (change >= ProductionChangePercent)
            {
                all.Add(new("ProductionUp", "Good", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightProductionUp, N(change)), null));
            }
        }

        return [.. all.Select((x, i) => (x, i)).OrderBy(p => Rank(p.x.Severity)).ThenBy(p => p.i).Take(3).Select(p => p.x)];
    }

    public static int Rank(string severity) => severity switch
    {
        "Danger" => 0,
        "Warning" => 1,
        "Info" => 2,
        _ => 3,
    };

    private static string N(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
