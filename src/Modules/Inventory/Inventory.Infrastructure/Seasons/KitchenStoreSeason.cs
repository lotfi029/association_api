using Inventory.Domain.Errors;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Infrastructure.Seasons;

/// <summary>SE-A1 (N4/E3): the season a new receipt or purchase order into <paramref name="warehouseId"/>
/// belongs to - null for a main warehouse; the kitchen's Active season for a kitchen store, or 409
/// <c>Season.NoActiveSeason</c> when it has none. <paramref name="sourceKitchenId"/> covers a kitchen-raised
/// PO into a main warehouse (legacy mode); a system caller passes <paramref name="required"/> false and
/// gets null rather than a failure.</summary>
internal static class KitchenStoreSeason
{
    public static async Task<Result<Guid?>> ResolveAsync(
        InventoryDbContext db, IKitchenSeasonReader seasons, Guid warehouseId, Guid? sourceKitchenId, bool required, CancellationToken ct)
    {
        Guid? kitchenId = await db.Warehouses.Where(w => w.Id == warehouseId).Select(w => w.KitchenId).FirstOrDefaultAsync(ct) ?? sourceKitchenId;
        if (kitchenId is not { } kitchen)
        {
            return Result.Success<Guid?>(null);
        }

        Guid? seasonId = await seasons.GetActiveSeasonIdAsync(kitchen, ct);
        return seasonId is null && required
            ? Result.Failure<Guid?>(SeasonErrors.NoActiveSeason)
            : Result.Success(seasonId);
    }
}
