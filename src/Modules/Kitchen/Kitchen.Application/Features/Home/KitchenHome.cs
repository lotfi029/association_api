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
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Home;

internal sealed class GetKitchenHomeValidator : AbstractValidator<GetKitchenHomeQuery>
{
    public GetKitchenHomeValidator()
    {
        RuleFor(x => x.GroupBy).Must(g => g is null || KitchenHomePeriod.Units.Contains(g))
            .WithMessage("التجميع يجب أن يكون يومًا أو أسبوعًا أو شهرًا أو سنة.");
        RuleFor(x => x).Must(x => x.From is null || x.To is null || x.From <= x.To)
            .WithMessage("تاريخ البداية يجب ألا يكون بعد تاريخ النهاية.");
        RuleFor(x => x).Must(x => x.From is null || x.To is null || x.To.Value.DayNumber - x.From.Value.DayNumber < KitchenHomePeriod.MaxDays)
            .WithMessage("الفترة لا تزيد عن 3 سنوات.");
    }
}

/// <summary>KL-A4 (2026-12-05): <c>GET /api/kitchen/home?from&amp;to&amp;groupBy</c> - the kitchen home on one period, every production
/// line (no warehouse, no kitchen, no fund). Every meal cost goes through <see cref="LineOtherCosts.BatchUnitCost"/> (materials +
/// extras + other costs); the "today" figures compare with the same weekday a week earlier through the same daily maps. Set-based:
/// a fixed number of queries whatever the period.</summary>
internal sealed class GetKitchenHomeHandler(
    KitchenDbContext db, ICurrentUser currentUser, TimeProvider time, IKitchenExtraSettingsReader settings)
    : IQueryHandler<GetKitchenHomeQuery, KitchenHome>
{
    private const int MaxLineRows = 500;
    private const int MaxWarnings = 5;

    public async Task<Result<KitchenHome>> HandleAsync(GetKitchenHomeQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(time);
        DateOnly to = query.To is { } t && t < today ? t : today;
        DateOnly from = query.From is { } f ? (f > to ? to : f) : to.AddDays(-29);
        if (to.DayNumber - from.DayNumber >= KitchenHomePeriod.MaxDays)
        {
            from = to.AddDays(1 - KitchenHomePeriod.MaxDays);
        }

        string groupBy = query.GroupBy ?? "week";
        DateTime now = time.GetUtcNow().UtcDateTime;
        bool cost = currentUser.HasPermission(KitchenPermissions.Costing.View);

        int length = to.DayNumber - from.DayNumber + 1;
        DateOnly prevFrom = from.AddDays(-length);
        DateOnly prevTo = from.AddDays(-1);
        DateOnly weekAgo = to.AddDays(-7);
        DateOnly dataFrom = prevFrom < weekAgo ? prevFrom : weekAgo;
        DateTime dataFromUtc = OrganizationCalendar.LocalDayStartUtc(dataFrom);
        DateTime dataToUtc = OrganizationCalendar.LocalDayStartUtc(to.AddDays(1));

        IQueryable<ProductionLine> lines = db.ProductionLines.AsNoTracking();

        // Both sums come from the same lines, so what was produced of a day's plan never counts a line the plan leaves out.
        var byPlannedDate = await lines
            .Where(l => l.PlannedDate >= dataFrom && l.PlannedDate <= to && l.Status != ProductionLineStatus.Cancelled)
            .GroupBy(l => l.PlannedDate)
            .Select(g => new { g.Key, Planned = g.Sum(l => l.PlannedServings), Produced = g.Sum(l => l.ProducedServings) })
            .ToListAsync(ct);
        var planned = byPlannedDate.ToDictionary(g => g.Key, g => g.Planned);
        var producedOfPlanned = byPlannedDate.ToDictionary(g => g.Key, g => g.Produced);

        var runs = await db.ProductionRuns.AsNoTracking()
            .Where(r => r.EndAtUtc >= dataFromUtc && r.EndAtUtc < dataToUtc)
            .Select(r => new { r.EndAtUtc, r.Servings }).ToListAsync(ct);
        var produced = runs.GroupBy(r => OrganizationCalendar.ToLocalDate(r.EndAtUtc))
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Servings));

        var ledger = await db.MealTransactions
            .Where(x => x.TransactionType == MealTransactionType.Distributed && x.TransactionDate >= dataFromUtc && x.TransactionDate < dataToUtc)
            .Select(x => new { x.TransactionDate, x.Quantity, x.SourceDocumentType, x.SourceDocumentId }).ToListAsync(ct);
        var ledgerByDate = ledger.Select(x => new { Date = OrganizationCalendar.ToLocalDate(x.TransactionDate), x.Quantity, x.SourceDocumentType, x.SourceDocumentId }).ToList();
        // KLF M1: every range sum is a prefix-sum lookup, so the series costs one pass over the days whatever the grouping.
        DailySums plannedSums = new(dataFrom, to);
        foreach (KeyValuePair<DateOnly, int> kv in planned)
        {
            plannedSums.Add(kv.Key, kv.Value);
        }

        DailySums producedSums = new(dataFrom, to);
        foreach (KeyValuePair<DateOnly, int> kv in produced)
        {
            producedSums.Add(kv.Key, kv.Value);
        }

        DailySums distributedSums = new(dataFrom, to);
        foreach (var x in ledgerByDate)
        {
            distributedSums.Add(x.Date, -x.Quantity);
        }

        int Distributed(DateOnly a, DateOnly b) => (int)Math.Max(0, distributedSums.Sum(a, b));
        int Sum(DailySums sums, DateOnly a, DateOnly b) => (int)sums.Sum(a, b);

        List<CostedBatch> batches = cost ? await BatchesAsync(prevFrom, to, ct) : [];
        DailySums costValue = new(dataFrom, to);
        DailySums costQty = new(dataFrom, to);
        foreach (CostedBatch b in batches.Where(b => b.Unit is not null))
        {
            costValue.Add(b.Date, b.Unit!.Value * b.Qty);
            costQty.Add(b.Date, b.Qty);
        }

        decimal? CostPerServing(DateOnly a, DateOnly b)
        {
            decimal qty = costQty.Sum(a, b);
            return qty > 0 ? decimal.Round(costValue.Sum(a, b) / qty, 2) : null;
        }

        KitchenHomeKpi? costKpi = null;
        if (cost && CostPerServing(from, to) is { } current)
        {
            costKpi = Kpi(current, CostPerServing(prevFrom, prevTo));
        }

        KitchenHomeKpis kpis = new(
            Kpi(planned.GetValueOrDefault(to), planned.GetValueOrDefault(weekAgo)),
            Kpi(produced.GetValueOrDefault(to), produced.GetValueOrDefault(weekAgo)),
            Kpi(Distributed(to, to), Distributed(weekAgo, weekAgo)),
            Kpi(Sum(plannedSums, from, to), Sum(plannedSums, prevFrom, prevTo)),
            Kpi(Sum(producedSums, from, to), Sum(producedSums, prevFrom, prevTo)),
            Kpi(Distributed(from, to), Distributed(prevFrom, prevTo)),
            costKpi,
            Kpi(producedOfPlanned.GetValueOrDefault(to), producedOfPlanned.GetValueOrDefault(weekAgo)));

        List<KitchenHomeBucket> series = [.. KitchenHomePeriod.Buckets(from, to, groupBy).Select(b => new KitchenHomeBucket(
            b.From, b.To, Sum(plannedSums, b.From, b.To), Sum(producedSums, b.From, b.To), Distributed(b.From, b.To),
            cost ? CostPerServing(b.From, b.To) : null))];

        var byStatus = await lines.Where(l => l.PlannedDate >= from && l.PlannedDate <= to)
            .GroupBy(l => l.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        List<KitchenDashboardLineCount> linesByStatus = [.. LineStatusView.Shown.Select(s => new KitchenDashboardLineCount(
            s.ToString(), byStatus.Where(x => LineStatusView.Display(x.Key) == s).Sum(x => x.Count)))];

        KitchenHomeLineCosts? lineCosts = cost ? await LineCostsAsync(lines, from, to, ct) : null;
        KitchenHomeReadyMeals ready = await ReadyMealsAsync(now, ct);

        var inPeriod = ledgerByDate.Where(x => x.Date >= from && x.Date <= to).ToList();
        List<KitchenHomeRecipient> recipients = await RecipientsAsync(
            [.. inPeriod.Select(x => (x.SourceDocumentType, x.SourceDocumentId, x.Quantity))], ct);

        KitchenHomeSettings config = await settings.GetHomeAsync(ct);
        List<KitchenHomeInsight> insights = HomeInsights.Build(kpis, config.MealCostTarget, ready);
        return new KitchenHome(from, to, groupBy, kpis, linesByStatus, series, config.MealCostTarget, lineCosts, ready, recipients, insights);
    }

    private static KitchenHomeKpi Kpi(decimal value, decimal? previous) =>
        new(value, previous, previous is > 0 ? decimal.Round((value - previous.Value) * 100m / previous.Value, 1) : null);

    private sealed record CostedBatch(DateOnly Date, int Qty, decimal? Unit);

    /// <summary>The meal batches produced from <paramref name="a"/> to <paramref name="b"/>, each at its materials unit cost + its
    /// line's other costs per produced serving (KMC).</summary>
    private async Task<List<CostedBatch>> BatchesAsync(DateOnly a, DateOnly b, CancellationToken ct)
    {
        DateTime fromUtc = OrganizationCalendar.LocalDayStartUtc(a);
        DateTime toUtc = OrganizationCalendar.LocalDayStartUtc(b.AddDays(1));
        var rows = await db.MealBatches.AsNoTracking()
            .Where(x => x.ProducedAtUtc >= fromUtc && x.ProducedAtUtc < toUtc)
            .Select(x => new { x.ProducedAtUtc, x.ProducedQty, x.UnitCost, x.ProductionLineId }).ToListAsync(ct);
        Dictionary<Guid, decimal> other = await LineOtherCosts.PerProducedServingAsync(db, [.. rows.Select(x => x.ProductionLineId).Distinct()], ct);
        return [.. rows.Select(x => new CostedBatch(
            OrganizationCalendar.ToLocalDate(x.ProducedAtUtc), x.ProducedQty,
            LineOtherCosts.BatchUnitCost(x.UnitCost, other.GetValueOrDefault(x.ProductionLineId))))];
    }

    private async Task<KitchenHomeLineCosts> LineCostsAsync(IQueryable<ProductionLine> lines, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = await lines.Where(l => l.PlannedDate >= from && l.PlannedDate <= to && l.Status != ProductionLineStatus.Cancelled)
            .Select(l => new { l.Id, l.Number, l.NameAr, l.MealId, l.PlannedDate, l.Status, l.PlannedServings, l.ProducedServings, l.EstCost })
            .ToListAsync(ct);
        Dictionary<Guid, LineMoney> money = await LineMoneyReader.ReadAsync(db, [.. rows.Select(r => r.Id)], ct);

        List<KitchenHomeLineCost> all = [.. rows.Select(r =>
        {
            LineMoney m = money[r.Id];
            bool done = r.ProducedServings > 0;
            decimal materials = done ? m.Materials : r.EstCost ?? 0;
            (decimal? perServing, bool estimated) = LineOtherCosts.PerServing(m.Materials, m.Other, r.ProducedServings, r.EstCost, r.PlannedServings);
            return new KitchenHomeLineCost(
                r.Id, r.Number, r.NameAr, r.PlannedDate, LineStatusView.Display(r.Status).ToString(), done ? r.ProducedServings : r.PlannedServings,
                decimal.Round(materials, 2), decimal.Round(m.Other, 2), decimal.Round(materials + m.Other, 2), perServing, estimated,
                done && r.Status is not (ProductionLineStatus.Produced or ProductionLineStatus.ClosedShort));
        })];

        List<KitchenHomeLineCost> shown = [.. all.OrderByDescending(l => l.PlannedDate).ThenByDescending(l => l.Number, StringComparer.Ordinal).Take(MaxLineRows)];
        var mealOf = rows.Where(r => r.NameAr is null).ToDictionary(r => r.Id, r => r.MealId);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, shown.Where(l => mealOf.ContainsKey(l.LineId)).Select(l => mealOf[l.LineId]), ct);
        shown = [.. shown.Select(l => l.DisplayNameAr is null && mealOf.TryGetValue(l.LineId, out Guid meal) ? l with { DisplayNameAr = meals.GetValueOrDefault(meal) } : l)];

        decimal total = all.Sum(l => l.Total);
        int servings = all.Sum(l => l.Servings);
        return new KitchenHomeLineCosts(shown, all.Count, total, servings, servings > 0 ? decimal.Round(total / servings, 4) : null);
    }

    private async Task<KitchenHomeReadyMeals> ReadyMealsAsync(DateTime now, CancellationToken ct)
    {
        var onHand = await db.MealBatches.AsNoTracking().Where(b => b.RemainingQty > 0)
            .Select(b => new { b.Id, b.Number, b.MealId, b.RemainingQty, b.UseByUtc }).ToListAsync(ct);
        KitchenNumbers numbers = await KitchenNumbers.ReadAsync(db, ct);
        var expiring = onHand.Where(b => MealsNearExpiry.IsNear(b.UseByUtc, now, numbers)).OrderBy(b => b.UseByUtc).ThenBy(b => b.Number, StringComparer.Ordinal).ToList();
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, expiring.Take(MaxWarnings).Select(b => b.MealId), ct);
        int open = await db.MealDistributions
            .CountAsync(d => d.Status != MealDistributionStatus.Delivered && d.Status != MealDistributionStatus.Cancelled, ct);

        return new KitchenHomeReadyMeals(
            onHand.Where(b => b.UseByUtc > now).Sum(b => b.RemainingQty), expiring.Count, expiring.Sum(b => b.RemainingQty),
            onHand.Where(b => b.UseByUtc <= now).Sum(b => b.RemainingQty), open,
            [.. expiring.Take(MaxWarnings).Select(b => new KitchenHomeExpiryWarning(b.Id, b.Number, b.MealId, meals.GetValueOrDefault(b.MealId), b.RemainingQty, b.UseByUtc))],
            numbers.MealsExpiringHours);
    }

    /// <summary>Net distributed servings by recipient group: a distribution's own ledger rows count for its mode, a waste
    /// reclassification (a delivery shortfall) counts against the distribution it came from.</summary>
    private async Task<List<KitchenHomeRecipient>> RecipientsAsync(List<(string? Type, Guid? Id, decimal Qty)> rows, CancellationToken ct)
    {
        List<Guid> wasteIds = [.. rows.Where(r => r.Type == nameof(MealWaste) && r.Id is not null).Select(r => r.Id!.Value).Distinct()];
        Dictionary<Guid, Guid?> wasteSource = wasteIds.Count == 0 ? [] : await db.MealWaste.AsNoTracking()
            .Where(w => wasteIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.SourceDistributionId, ct);

        Guid? DistributionOf((string? Type, Guid? Id, decimal Qty) r) =>
            r.Id is not { } id ? null
            : r.Type == nameof(MealDistribution) ? id
            : r.Type == nameof(MealWaste) ? wasteSource.GetValueOrDefault(id)
            : null;

        List<Guid> distributionIds = [.. rows.Select(DistributionOf).Where(id => id is not null).Select(id => id!.Value).Distinct()];
        Dictionary<Guid, MealDistributionMode> modes = distributionIds.Count == 0 ? [] : await db.MealDistributions.AsNoTracking()
            .Where(d => distributionIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Mode, ct);

        Dictionary<string, decimal> net = new() { ["Beneficiaries"] = 0, ["Bulk"] = 0, ["Sponsor"] = 0, ["Other"] = 0 };
        foreach ((string? Type, Guid? Id, decimal Qty) r in rows)
        {
            string mode = DistributionOf(r) is { } d && modes.TryGetValue(d, out MealDistributionMode m) ? m.ToString() : "Other";
            net[mode] -= r.Qty;
        }

        return [.. net.Where(kv => kv.Key != "Other" || kv.Value > 0)
            .Select(kv => new KitchenHomeRecipient(kv.Key, KitchenLabels.Recipient(kv.Key), (int)Math.Max(0, kv.Value)))];
    }
}

/// <summary>KLF M1: per-day values with prefix sums - <see cref="Sum"/> of any day range is two lookups. Days outside
/// [start, end] are ignored on add and clamped on read.</summary>
internal sealed class DailySums(DateOnly start, DateOnly end)
{
    private readonly decimal[] _days = new decimal[Math.Max(0, end.DayNumber - start.DayNumber + 1)];
    private decimal[]? _prefix;

    public void Add(DateOnly date, decimal value)
    {
        int i = date.DayNumber - start.DayNumber;
        if (i >= 0 && i < _days.Length)
        {
            _days[i] += value;
            _prefix = null;
        }
    }

    public decimal Sum(DateOnly a, DateOnly b)
    {
        if (_prefix is null)
        {
            _prefix = new decimal[_days.Length + 1];
            for (int i = 0; i < _days.Length; i++)
            {
                _prefix[i + 1] = _prefix[i] + _days[i];
            }
        }

        int lo = Math.Max(0, a.DayNumber - start.DayNumber);
        int hi = Math.Min(_days.Length - 1, b.DayNumber - start.DayNumber);
        return hi < lo ? 0 : _prefix[hi + 1] - _prefix[lo];
    }
}

/// <summary>KL-A4: the home's period - the allowed units and the bars.</summary>
internal static class KitchenHomePeriod
{
    public const int MaxDays = 1096;

    public static readonly string[] Units = ["day", "week", "month", "year"];

    /// <summary>One bar per unit from <paramref name="from"/> to <paramref name="to"/>, the first and last clamped to the period. A week
    /// runs Saturday to Friday.</summary>
    public static IEnumerable<(DateOnly From, DateOnly To)> Buckets(DateOnly from, DateOnly to, string groupBy)
    {
        DateOnly start = from;
        while (start <= to)
        {
            DateOnly end = groupBy switch
            {
                "day" => start,
                "week" => start.AddDays(((int)DayOfWeek.Friday - (int)start.DayOfWeek + 7) % 7),
                "month" => new DateOnly(start.Year, start.Month, 1).AddMonths(1).AddDays(-1),
                _ => new DateOnly(start.Year, 12, 31),
            };
            if (end > to)
            {
                end = to;
            }

            yield return (start, end);
            start = end.AddDays(1);
        }
    }
}

/// <summary>KH: the home's sentences - at most 3, most severe first (Danger, Warning, Info, Good). Pure; numbers are Latin digits.</summary>
internal static class HomeInsights
{
    private const decimal ProductionChangePercent = 20;

    public static List<KitchenHomeInsight> Build(KitchenHomeKpis kpis, decimal? target, KitchenHomeReadyMeals ready)
    {
        List<KitchenHomeInsight> all = [];
        if (ready.BatchesExpiring > 0)
        {
            all.Add(new("Expiring", "Warning", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightExpiring, ready.BatchesExpiring, ready.ServingsExpiring, KitchenLabels.Hours(ready.ExpiringHours)), "meals"));
        }

        if (target is > 0 && kpis.CostPerServing?.Value is { } period)
        {
            decimal t = target.Value;
            all.Add(period > t
                ? new("CostAbove", "Warning", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightCostAbove, N(period), N(t), N(decimal.Round((period - t) * 100 / t, 1))), "costs")
                : new("CostBelow", "Good", string.Format(CultureInfo.InvariantCulture, KitchenLabels.InsightCostBelow, N(period), N(t)), "costs"));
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
