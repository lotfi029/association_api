using Kitchen.Contracts;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Lines;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Kitchen.Application.Features.Waiting;

/// <summary>Kinds 22 and 24: the lines that are ready to start, and the finished ones that still keep materials
/// (<see cref="LineLeftovers"/>). Told at once.</summary>
internal sealed class LinesWaitingNow(KitchenDbContext db) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [KitchenKinds.LineReadyToStart, KitchenKinds.LeftoversToReturn];

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        Guid[] keeping = [.. (await LineLeftovers.ReadAsync(db, db.ProductionLines, ct)).Select(x => x.LineId).Distinct()];
        return
        [
            .. await WaitingLine.RecordsAsync(db, LinesWaiting.ReadyToStart(db), KitchenKinds.LineReadyToStart, KitchenPermissions.Production.Produce, ct),
            .. await WaitingLine.RecordsAsync(
                db, db.ProductionLines.Where(l => keeping.Contains(l.Id)), KitchenKinds.LeftoversToReturn, KitchenPermissions.Production.Produce, ct),
        ];
    }
}
