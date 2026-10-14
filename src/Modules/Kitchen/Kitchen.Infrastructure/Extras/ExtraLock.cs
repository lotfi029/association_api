using Kitchen.Domain.Production;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Extras;

/// <summary>
/// KX (exec review R1): the extra row lock - always taken AFTER the kitchen row (FOR SHARE, in the scope gate) and
/// <c>KitchenReadinessLock</c>, the order every kitchen write uses (kitchen row → readiness advisory → document rows,
/// N12). Approve, reject, cancel, reduce and the PO inbox handlers load the extra UNLOCKED (no tracking) only to find its
/// kitchen, pass the scope gate, take the readiness lock, then call this: <c>SELECT … FOR UPDATE</c> and a fresh tracked
/// read, whose status the caller re-checks (two racing actions: one wins, the other sees the new status and returns 409 -
/// never a 40P01). Reading the row tracked before the lock would hand back a stale instance (the Kitchen R10 lesson).
/// <para><b>AMS0002-exempt, per-method</b> (Kitchen's non-handler-helper list): every caller passed the extra's kitchen scope
/// gate, or is a system-authored inbox reaction.</para>
/// </summary>
internal static class ExtraLock
{
#pragma warning disable AMS0002 // the caller already passed the extra's kitchen scope gate or is system-authored - see class doc comment
    public static async Task<ProductionExtra?> LockAsync(KitchenDbContext db, Guid extraId, CancellationToken ct)
    {
        List<Guid> locked = await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM kit.\"ProductionExtras\" WHERE \"Id\" = {extraId} FOR UPDATE")
            .ToListAsync(ct);
        return locked.Count == 0 ? null : await db.ProductionExtras.FirstOrDefaultAsync(e => e.Id == extraId, ct);
    }
#pragma warning restore AMS0002
}
