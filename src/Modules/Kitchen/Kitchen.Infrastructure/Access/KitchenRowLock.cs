using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Access;

/// <summary>
/// RV4 (KIT-L2): the kitchen ROW lock a season close takes before its close check. User writes take the same row
/// <c>FOR SHARE</c> in <see cref="KitchenScopeGuard.EnsureKitchenWritableAsync"/>, so a close waits for in-flight
/// writes to commit (and the close check then sees their documents), and a write that starts after the close sees the
/// kitchen inactive (409 <c>Kitchen.Inactive</c>).
/// <para><b>Lock order (N12), every kitchen path:</b> kitchen row → readiness advisory lock → document rows.
/// <c>scripts/kproof/check-readiness-lock.mjs</c> enforces the first arrow.</para>
/// </summary>
internal static class KitchenRowLock
{
    public static async Task LockForUpdateAsync(KitchenDbContext db, Guid kitchenId, CancellationToken ct) =>
        await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM kit.\"Kitchens\" WHERE \"Id\" = {kitchenId} FOR UPDATE")
            .ToListAsync(ct);
}
