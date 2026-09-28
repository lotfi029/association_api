using Kitchen.Domain.Enums;
using Kitchen.Domain.Seasons;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Seasons;

/// <summary>SE-A1 (E3/N3): stamps Added season-stamped rows with their kitchen's Active season, from
/// <c>KitchenDbContext.SaveChangesAsync</c>. <b>AMS0002-exempt, per-method</b>: it runs inside the save of
/// a command whose handler has already passed its own kitchen scope check (or of a system process with no
/// caller), and it only reads the Active season id of the kitchens those very rows belong to.</summary>
internal static class SeasonStamping
{
#pragma warning disable AMS0002 // stamps rows the caller already scope-checked with their own kitchen's season - see class doc comment
    public static async Task StampAddedAsync(KitchenDbContext db, CancellationToken ct)
    {
        List<ISeasonStamped> added = [.. db.ChangeTracker.Entries<ISeasonStamped>()
            .Where(e => e.State == EntityState.Added && e.Entity.SeasonId == null)
            .Select(e => e.Entity)];
        if (added.Count == 0)
        {
            return;
        }

        Guid[] kitchenIds = [.. added.Select(a => a.KitchenId).Distinct()];
        Dictionary<Guid, Guid> active = await db.Seasons.AsNoTracking()
            .Where(s => kitchenIds.Contains(s.KitchenId) && s.Status == SeasonStatus.Active)
            .ToDictionaryAsync(s => s.KitchenId, s => s.Id, ct);

        foreach (ISeasonStamped row in added)
        {
            if (active.TryGetValue(row.KitchenId, out Guid seasonId))
            {
                row.StampSeason(seasonId);
            }
        }
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // the kitchen's own Active season id, for a caller that already passed the kitchen scope - see class doc comment
    /// <summary>The kitchen's Active season id, or null.</summary>
    public static async Task<Guid?> ActiveSeasonIdAsync(KitchenDbContext db, Guid kitchenId, CancellationToken ct) =>
        await db.Seasons.AsNoTracking()
            .Where(s => s.KitchenId == kitchenId && s.Status == SeasonStatus.Active)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(ct);
#pragma warning restore AMS0002
}
