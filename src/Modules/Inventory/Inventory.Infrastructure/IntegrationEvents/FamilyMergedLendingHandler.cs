using BuildingBlocks.Events;
using BuildingBlocks.Outbox;
using Finance.Contracts.Events;
using Inventory.Contracts.Events;
using Inventory.Domain.Lending;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.IntegrationEvents;

/// <summary>
/// LR (owner review R6): a household was merged into another - its OPEN lendings (Active / PartiallyReturned) follow the
/// surviving household (<c>MergedFromFamilyId</c> keeps where they came from) and each raises <c>LendingMovedByMerge</c> for the
/// timeline; closed lendings stay on the merged household (history), and household reads include merged-in families. A
/// Draft lending blocks the merge itself (<c>draftLending</c>), so none can be here. Idempotent: the inbox dedupes the event
/// id, and a lending already moved is no longer on the source. Stages its writes; the inbox decorator commits.
/// </summary>
internal sealed class FamilyMergedLendingHandler(InventoryDbContext db, TimeProvider timeProvider) : IIntegrationEventHandler<FamilyMerged>
{
#pragma warning disable AMS0002 // system-authored reaction to an already-gated family merge - no caller to scope by
    public async Task HandleAsync(FamilyMerged @event, CancellationToken ct)
    {
        List<Lending> open = await db.Lendings
            .Where(l => l.FamilyId == @event.FromFamilyId && (l.Status == LendingStatus.Active || l.Status == LendingStatus.PartiallyReturned))
            .ToListAsync(ct);
        foreach (Lending lending in open)
        {
            lending.MoveToFamily(@event.IntoFamilyId);
            db.Outbox().Enqueue(new LendingMovedByMerge(
                Guid.CreateVersion7(), timeProvider.GetUtcNow(), lending.Id, lending.Number, @event.FromFamilyId, @event.IntoFamilyId));
        }
    }
#pragma warning restore AMS0002
}
