using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KPW (owner, 2026-12-02): the one place a production line's «تكاليف أخرى» are counted - its own live costs plus its share of
/// the request-wide ones (older KOC costs with no line, or a line that is no longer live), split over the request's live lines by
/// produced servings, else by planned servings (the remainder on the last line, by id). The line card, the request reports, the
/// cost-per-serving and season reports all read it, so a line's meal cost = (materials + other costs) ÷ servings everywhere.
/// </summary>
internal static class LineOtherCosts
{
#pragma warning disable AMS0002 // KPW: the line ids come from lines the caller already read through ApplyKitchenScope.
    public static async Task<Dictionary<Guid, decimal>> ReadAsync(KitchenDbContext db, IReadOnlyCollection<Guid> lineIds, CancellationToken ct)
    {
        var result = lineIds.Distinct().ToDictionary(id => id, _ => 0m);
        if (result.Count == 0)
        {
            return result;
        }

        List<Guid> ids = [.. result.Keys];
        List<Guid> requestIds = await db.ProductionLines.AsNoTracking().Where(l => ids.Contains(l.Id)).Select(l => l.RequestId).Distinct().ToListAsync(ct);
        var costs = await db.ProductionRequestOtherCosts.AsNoTracking()
            .Where(c => requestIds.Contains(c.RequestId) && c.RemovedAtUtc == null)
            .Select(c => new { c.RequestId, c.LineId, c.Total }).ToListAsync(ct);
        if (costs.Count == 0)
        {
            return result;
        }

        var lines = await db.ProductionLines.AsNoTracking().Where(l => requestIds.Contains(l.RequestId))
            .Select(l => new { l.Id, l.RequestId, l.Status, l.ProducedServings, l.PlannedServings }).ToListAsync(ct);
        foreach (var request in lines.GroupBy(l => l.RequestId))
        {
            var live = request.Where(l => l.Status != ProductionLineStatus.Cancelled).OrderBy(l => l.Id).ToList();
            decimal wide = 0;
            foreach (var c in costs.Where(c => c.RequestId == request.Key))
            {
                if (c.LineId is { } lineId && live.Any(l => l.Id == lineId))
                {
                    if (result.ContainsKey(lineId))
                    {
                        result[lineId] += c.Total;
                    }

                    continue;
                }

                wide += c.Total;
            }

            if (wide == 0 || live.Count == 0)
            {
                continue;
            }

            bool byProduced = live.Any(l => l.ProducedServings > 0);
            var weights = live.Select(l => (l.Id, Weight: (decimal)(byProduced ? l.ProducedServings : l.PlannedServings))).Where(w => w.Weight > 0).ToList();
            decimal sum = weights.Sum(w => w.Weight);
            if (sum <= 0)
            {
                continue;
            }

            decimal left = wide;
            for (int i = 0; i < weights.Count; i++)
            {
                decimal share = i == weights.Count - 1 ? left : Math.Round(wide * weights[i].Weight / sum, 2);
                left -= share;
                if (result.ContainsKey(weights[i].Id))
                {
                    result[weights[i].Id] += share;
                }
            }
        }

        return result.ToDictionary(kv => kv.Key, kv => decimal.Round(kv.Value, 2));
    }
#pragma warning restore AMS0002

    /// <summary>The cost of one meal: (materials + other) ÷ produced; with nothing produced, (estimate + other) ÷ planned, marked
    /// estimated.</summary>
    public static (decimal? PerServing, bool Estimated) PerServing(decimal materials, decimal other, int produced, decimal? estimate, int planned) =>
        produced > 0 ? (decimal.Round((materials + other) / produced, 4), false)
        : planned > 0 && (estimate is not null || other > 0) ? (decimal.Round(((estimate ?? 0) + other) / planned, 4), true)
        : (null, false);

    /// <summary>Owner (2026-12-03): the line's «تكاليف أخرى» per produced serving - what a meal batch of the line adds to its stored
    /// materials unit cost on read (batch window, expiry and waste reports). A line that has produced nothing adds 0.</summary>
    public static async Task<Dictionary<Guid, decimal>> PerProducedServingAsync(KitchenDbContext db, IReadOnlyCollection<Guid> lineIds, CancellationToken ct)
    {
        Dictionary<Guid, decimal> other = await ReadAsync(db, lineIds, ct);
        if (other.Values.All(v => v == 0))
        {
            return other.ToDictionary(kv => kv.Key, _ => 0m);
        }

        List<Guid> ids = [.. other.Keys];
#pragma warning disable AMS0002 // the line ids come from batches or lines the caller already read through ApplyKitchenScope.
        Dictionary<Guid, int> produced = await db.ProductionLines.AsNoTracking().Where(l => ids.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.ProducedServings, ct);
#pragma warning restore AMS0002
        return other.ToDictionary(kv => kv.Key, kv => produced.GetValueOrDefault(kv.Key) is > 0 and var n ? decimal.Round(kv.Value / n, 4) : 0m);
    }

    /// <summary>A batch's cost of one meal: the stored materials unit cost + the line's other costs per produced serving.</summary>
    public static decimal? BatchUnitCost(decimal? materials, decimal otherPerServing) =>
        materials is null && otherPerServing == 0 ? null : decimal.Round((materials ?? 0) + otherPerServing, 4);
}
