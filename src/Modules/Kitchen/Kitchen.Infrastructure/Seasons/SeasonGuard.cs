using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Infrastructure.Seasons;

/// <summary>SE-A1 (E3): a handler that creates a kitchen document calls this right after its kitchen
/// writable check - no Active season means no new documents (409 <c>Season.NoActiveSeason</c>). Reads and
/// edits of existing documents stay open. The stamp itself is written by <see cref="SeasonStamping"/>.</summary>
internal static class SeasonGuard
{
    public static async Task<Result> RequireActiveAsync(KitchenDbContext db, Guid kitchenId, CancellationToken ct) =>
        await SeasonStamping.ActiveSeasonIdAsync(db, kitchenId, ct) is null
            ? Result.Failure(SeasonErrors.NoActiveSeason)
            : Result.Success();
}
