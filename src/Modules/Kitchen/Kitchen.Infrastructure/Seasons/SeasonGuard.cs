using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Infrastructure.Seasons;

/// <summary>KV2 (BRD G-5, P7): every kitchen document carries a season. The user picks it; the default is the kitchen's Active
/// season. A season that is not Active in that kitchen is refused for new documents.</summary>
internal static class SeasonGuard
{
#pragma warning disable AMS0002 // the kitchen's own active season id; every caller passed the kitchen scope gate first (or is Inventory's reader, by kitchen id)
    public static Task<Guid?> ActiveSeasonIdAsync(KitchenDbContext db, Guid kitchenId, CancellationToken ct) =>
        db.Seasons.AsNoTracking()
            .Where(s => s.KitchenId == kitchenId && s.Status == SeasonStatus.Active)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(ct);

    /// <summary>The season for a new document: <paramref name="seasonId"/> when given (it must be Active and this kitchen's),
    /// else the kitchen's Active season; none → <c>ProductionRequest.SeasonRequired</c>.</summary>
    public static async Task<Result<Guid>> ResolveAsync(KitchenDbContext db, Guid kitchenId, Guid? seasonId, CancellationToken ct)
    {
        if (seasonId is { } id)
        {
            bool ok = await db.Seasons.AnyAsync(s => s.Id == id && s.KitchenId == kitchenId && s.Status == SeasonStatus.Active, ct);
            return ok ? id : ProductionRequestErrors.SeasonNotActive;
        }

        Guid? active = await ActiveSeasonIdAsync(db, kitchenId, ct);
        return active is { } a ? a : ProductionRequestErrors.SeasonRequired;
    }
#pragma warning restore AMS0002

    public static async Task<Result> RequireActiveAsync(KitchenDbContext db, Guid kitchenId, CancellationToken ct) =>
        await ActiveSeasonIdAsync(db, kitchenId, ct) is null
            ? Result.Failure(SeasonErrors.NoActiveSeason)
            : Result.Success();
}
