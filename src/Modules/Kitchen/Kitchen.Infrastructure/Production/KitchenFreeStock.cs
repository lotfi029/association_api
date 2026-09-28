using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Production;

/// <summary>The kitchen's stock, per product: non-expired <c>KitchenStock</c> (<c>Quantity &gt; 0</c>, expiry null or on/after
/// <see cref="Today"/>) and what Ready orders outside a set reserve (their summed <c>ActualQty</c> - R1's reservation).</summary>
internal sealed record KitchenFreeStockSnapshot(DateOnly Today, IReadOnlyDictionary<Guid, decimal> Stock, IReadOnlyDictionary<Guid, decimal> Reserved)
{
    /// <summary>Stock minus the reservation, floored at 0.</summary>
    public decimal Free(Guid productId) => Math.Max(0, Stock.GetValueOrDefault(productId) - Reserved.GetValueOrDefault(productId));
}

/// <summary>
/// FIX-1 (A4): the ONE "free stock" rule. Release, availability, re-request and the plan-requirements read (through
/// <c>PlanShortageCalculator</c> / <c>KitchenAvailability</c>), readiness (<see cref="ProductionReadinessService"/>)
/// and the top-up (<see cref="TopUpService"/>) all read kitchen stock here, so they can never disagree again (the
/// SE-A2 KW11 stall, and the plan-date-vs-today stall of review A4):
/// <list type="bullet">
/// <item>expiry is always measured against <b>today</b> (<c>OrganizationCalendar.Today</c>, passed by the caller - this
/// helper is static and has no clock), never the plan's date - Produce consumes on today's date;</item>
/// <item>minus the lines of Ready orders <b>not</b> in <c>excludeOrderIds</c> (they will consume that stock at Produce),
/// floored at 0 per product.</item>
/// </list>
/// <para><b>AMS0002-exempt, per-method</b>: every caller has already passed its kitchen scope check (or is the
/// system-authored inbox / readiness pass); reads only the given kitchen. Listed in CLAUDE.md.</para>
/// </summary>
internal static class KitchenFreeStock
{
#pragma warning disable AMS0002 // one free-stock rule - every caller already scope-checked the kitchen; see class doc comment
    public static async Task<KitchenFreeStockSnapshot> ReadAsync(
        KitchenDbContext db, Guid kitchenId, IReadOnlyCollection<Guid> excludeOrderIds, DateOnly today, CancellationToken ct)
    {
        var stock = (await db.KitchenStock
                .Where(s => s.KitchenId == kitchenId && s.Quantity > 0 && (s.ExpiryDate == null || s.ExpiryDate >= today))
                .Select(s => new { s.ProductId, s.Quantity })
                .ToListAsync(ct))
            .GroupBy(s => s.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));

        Guid[] excluded = [.. excludeOrderIds];
        IQueryable<Guid> ready = db.ProductionOrders
            .Where(o => o.KitchenId == kitchenId && o.Status == ProductionOrderStatus.Ready && !excluded.Contains(o.Id))
            .Select(o => o.Id);
        var reserved = (await db.ProductionOrderLines
                .Where(l => ready.Contains(l.OrderId))
                .Select(l => new { l.ProductId, l.ActualQty })
                .ToListAsync(ct))
            .GroupBy(l => l.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.ActualQty));

        return new KitchenFreeStockSnapshot(today, stock, reserved);
    }
#pragma warning restore AMS0002

    /// <summary>Free stock per product (stock minus the reservation, floored at 0).</summary>
    public static async Task<Dictionary<Guid, decimal>> GetAsync(
        KitchenDbContext db, Guid kitchenId, IReadOnlyCollection<Guid> excludeOrderIds, DateOnly today, CancellationToken ct)
    {
        KitchenFreeStockSnapshot snapshot = await ReadAsync(db, kitchenId, excludeOrderIds, today, ct);
        return snapshot.Stock.Keys.Union(snapshot.Reserved.Keys).ToDictionary(p => p, snapshot.Free);
    }
}

/// <summary>
/// FIX-1 (C7, rev R5): the key of the per-kitchen readiness lock - <c>pg_advisory_xact_lock</c> through
/// <see cref="BuildingBlocks.Persistence.AdvisoryLock"/>, taken at the start of
/// <see cref="ProductionReadinessService.RefreshForKitchenAsync"/> (before its flush) and by <c>PlanCompletion</c>, so two
/// concurrent readiness passes for one kitchen can never both reserve the same stock. Built like
/// <c>BeneficiaryNeedLock</c>: a 16-bit namespace tag <c>0x4B52</c> ("KR") in the high bits, the kitchen id's random tail
/// (bytes 10-15) in the low 48 - a separate key family from every other advisory lock. Re-entrant within one
/// transaction. <b>Never change the derivation</b> once shipped.
/// </summary>
internal static class KitchenReadinessLock
{
    private const long NamespaceTag = 0x4B52;

    public static long KeyFor(Guid kitchenId)
    {
        Span<byte> bytes = stackalloc byte[16];
        kitchenId.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (NamespaceTag << 48) | tail;
    }

    public static Task AcquireAsync(KitchenDbContext db, Guid kitchenId, CancellationToken ct) =>
        BuildingBlocks.Persistence.AdvisoryLock.AcquireXactAsync(db, [KeyFor(kitchenId)], ct);
}
