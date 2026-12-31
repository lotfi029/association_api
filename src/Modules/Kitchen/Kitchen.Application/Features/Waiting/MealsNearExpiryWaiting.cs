using Kitchen.Application.Features.Home;
using Kitchen.Contracts;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Kitchen.Application.Features.Waiting;

/// <summary>Kind 19: the meal batches near their end, by the rule of the kitchen's home (<see cref="MealsNearExpiry"/>). It follows hours,
/// so it is told when they are reached and not in the morning.</summary>
internal sealed class MealsNearExpiryWaiting(KitchenDbContext db, TimeProvider time) : IWaitingSource
{
    private static readonly string[] MayAct = [KitchenPermissions.MealDistributions.Confirm, KitchenPermissions.MealWaste.Create];

    public IReadOnlyList<int> Kinds => [KitchenKinds.MealsNearExpiry];

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        KitchenNumbers numbers = await KitchenNumbers.ReadAsync(db, ct);
        var batches = await db.MealBatches.AsNoTracking().WhereNearExpiry(time.GetUtcNow().UtcDateTime, numbers)
            .Join(db.Meals, b => b.MealId, m => m.Id, (b, m) => new { b.Id, m.NameAr }).ToListAsync(ct);
        return [.. batches.Select(b => new WaitingRecord(KitchenKinds.MealsNearExpiry, b.Id, b.NameAr, MayAct))];
    }
}
