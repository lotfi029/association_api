using BuildingBlocks.Persistence;
using Inventory.Domain.Lookups;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Seeding;

/// <summary>
/// Plan §2.6: <c>contribution_kinds</c> is seeded with exactly two rows, in the same seed step
/// as every other lookup, not deferred to N3. Existence-check-then-insert, idempotent across
/// repeated boots (H6's own established pattern for this repository's own seeders - this project
/// seeds unattended on every host boot, unlike WBF's separate manually-invoked migrator).
/// </summary>
internal static class InventoryLookupSeeder
{
    public static async Task SeedAsync(InventoryDbContext db, CancellationToken ct)
    {
        if (!await db.ContributionKinds.AnyAsync(ct))
        {
            db.ContributionKinds.AddRange(
                ContributionKind.Create("سلع", routesToInventory: true).ValueOrThrow(),
                ContributionKind.Create("نقدي", routesToInventory: false).ValueOrThrow());

            await db.SaveChangesAsync(ct);
        }
    }
}
