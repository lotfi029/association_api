using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Lines;

/// <summary>
/// KLF (H3, owner decision 2026-12-09): materials a closed line (Produced / ClosedShort) still keeps stay with that line until
/// someone returns them by hand («إرجاع للمخزن»). This is the one read of what closed lines keep: the leftovers list, the home
/// decision and the store-retirement log use it. Retained per (line, item) = §12.3, floored at zero (<see cref="LineMaterials"/>).
/// </summary>
internal static class LineLeftovers
{
    public static readonly ProductionLineStatus[] Closed = [ProductionLineStatus.Produced, ProductionLineStatus.ClosedShort];

    /// <summary>(line, item, qty) of every closed line in <paramref name="lines"/> that still keeps something.</summary>
    public static async Task<List<(Guid LineId, Guid ItemId, decimal Qty)>> ReadAsync(
        KitchenDbContext db, IQueryable<ProductionLine> lines, CancellationToken ct)
    {
        var rows = await (
                from m in db.LineMaterialMovements
                join l in lines.Where(l => Closed.Contains(l.Status)) on m.LineId equals l.Id
                group m by new { m.LineId, m.ItemId, m.Kind } into g
                select new { g.Key.LineId, g.Key.ItemId, g.Key.Kind, Qty = g.Sum(m => m.Qty) })
            .AsNoTracking().ToListAsync(ct);
        return [.. rows.GroupBy(r => (r.LineId, r.ItemId))
            .Select(g => (g.Key.LineId, g.Key.ItemId, Qty: g.Sum(r => LineMaterialMovement.SignOf(r.Kind) * r.Qty)))
            .Where(x => x.Qty > 0)];
    }

#pragma warning disable AMS0002 // system boot log: a count of every closed line that keeps materials, no caller to scope
    public static async Task<int> CountAsync(KitchenDbContext db, CancellationToken ct) =>
        (await ReadAsync(db, db.ProductionLines, ct)).Select(x => x.LineId).Distinct().Count();
#pragma warning restore AMS0002
}
