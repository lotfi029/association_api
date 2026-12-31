using Kitchen.Application.Features.Home;
using Kitchen.Infrastructure;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;

namespace Kitchen.Application.Features.Waiting;

/// <summary>The numbers of kinds 21 and 23: the kitchen's settings (<see cref="KitchenNumbers"/>).</summary>
internal sealed class LineNumbers(KitchenDbContext db) : IKindNumbers
{
    public async Task<IReadOnlyDictionary<int, int>> GetAsync(CancellationToken ct = default)
    {
        KitchenNumbers numbers = await KitchenNumbers.ReadAsync(db, ct);
        return new Dictionary<int, int> { [KitchenKinds.LineShortOfMaterials] = numbers.LineShortDays, [KitchenKinds.LineToFinish] = numbers.LineFinishDays };
    }
}
