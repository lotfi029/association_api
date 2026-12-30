using Kitchen.Application.Features.Home;
using Kitchen.Infrastructure;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;

namespace Kitchen.Application.Features.Waiting;

/// <summary>The numbers of kinds 19 (hours) and 25 (days): the kitchen's own settings (<see cref="KitchenNumbers"/>).</summary>
internal sealed class MealAndOrderNumbers(KitchenDbContext db) : IKindNumbers
{
    public async Task<IReadOnlyDictionary<int, int>> GetAsync(CancellationToken ct = default)
    {
        KitchenNumbers numbers = await KitchenNumbers.ReadAsync(db, ct);
        return new Dictionary<int, int> { [KitchenKinds.MealsNearExpiry] = numbers.MealsExpiringHours, [KitchenKinds.OrderToConfirm] = numbers.DraftOrderDays };
    }
}
