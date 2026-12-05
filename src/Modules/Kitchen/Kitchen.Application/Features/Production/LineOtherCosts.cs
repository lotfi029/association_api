using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// PNK (owner, 2026-12-04): the one place a production line's «تكاليف أخرى» are counted - the sum of its live costs. The line
/// card, the reports and meal batches read it, so a line's meal cost = (materials + extras + other costs) ÷ servings everywhere.
/// </summary>
internal static class LineOtherCosts
{
#pragma warning disable AMS0002 // the line ids come from lines the caller already read through ApplyKitchenScope.
    public static async Task<Dictionary<Guid, decimal>> ReadAsync(KitchenDbContext db, IReadOnlyCollection<Guid> lineIds, CancellationToken ct)
    {
        var result = lineIds.Distinct().ToDictionary(id => id, _ => 0m);
        if (result.Count == 0)
        {
            return result;
        }

        List<Guid> ids = [.. result.Keys];
        var sums = await db.LineOtherCosts.AsNoTracking()
            .Where(c => ids.Contains(c.LineId) && c.RemovedAtUtc == null)
            .GroupBy(c => c.LineId)
            .Select(g => new { LineId = g.Key, Total = g.Sum(c => c.Total) })
            .ToListAsync(ct);
        foreach (var s in sums)
        {
            result[s.LineId] = decimal.Round(s.Total, 2);
        }

        return result;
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
