using BuildingBlocks.Persistence;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Seasons;

/// <summary>SE-A1 (N4): <see cref="IKitchenSeasonReader"/> for Inventory. <b>AMS0002-exempt, per-method</b>:
/// Inventory's callers have already passed their own warehouse guard on the kitchen store (or are the
/// system inbox handler); they hold no kitchen scope, and only a season id / code / name leaves here - the
/// same "caller already scoped it" shape as <see cref="KitchenRequestReader"/>.</summary>
internal sealed class KitchenSeasonReader(KitchenDbContext db) : IKitchenSeasonReader
{
    public Task<Guid?> GetActiveSeasonIdAsync(Guid kitchenId, CancellationToken ct = default) =>
        SeasonStamping.ActiveSeasonIdAsync(db, kitchenId, ct);

#pragma warning disable AMS0002 // season names for Inventory DTOs, by ids the caller already holds - see class doc comment
    public async Task<IReadOnlyList<SeasonRef>> GetAsync(IReadOnlyCollection<Guid> seasonIds, CancellationToken ct = default) =>
        seasonIds.Count == 0
            ? []
            : await db.Seasons.AsNoTracking()
                .Where(s => seasonIds.Contains(s.Id))
                .Select(s => new SeasonRef(s.Id, s.Code, s.NameAr, s.KitchenId, s.Status.ToString()))
                .ToListAsync(ct);
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // Finance F6: the season picker on a Kitchen-fund money document - Finance holds no kitchen scope (its scope is the fund); only id/code/name/kitchen/status leave here
    public async Task<IReadOnlyList<SeasonRef>> SearchAsync(Guid? kitchenId, string? search, int take, CancellationToken ct = default)
    {
        string? pattern = LikePattern.Contains(search);
        return await db.Seasons.AsNoTracking()
            .Where(s => kitchenId == null || s.KitchenId == kitchenId)
            .Where(s => pattern == null || EF.Functions.ILike(s.Code, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(s.NameAr, pattern, LikePattern.EscapeChar))
            .OrderByDescending(s => s.StartDate).ThenBy(s => s.Id)
            .Take(take)
            .Select(s => new SeasonRef(s.Id, s.Code, s.NameAr, s.KitchenId, s.Status.ToString()))
            .ToListAsync(ct);
    }
#pragma warning restore AMS0002
}
