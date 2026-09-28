using BuildingBlocks.Events;
using Kitchen.Contracts.Events;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.IntegrationEvents;

/// <summary>SE-A1 (N8): the kitchen's season closed and the kitchen was deactivated - its store(s) are
/// deactivated too (the close check has already emptied them). Idempotent (already inactive → nothing).
/// Stages its writes and never saves - <c>InboxDedupeDecorator</c> owns the commit. Warehouses are not an
/// AMS0002-watched type, so no pragma is needed.</summary>
internal sealed class KitchenSeasonClosedHandler(InventoryDbContext db) : IIntegrationEventHandler<KitchenSeasonClosed>
{
    public async Task HandleAsync(KitchenSeasonClosed @event, CancellationToken ct)
    {
        foreach (Domain.Warehouses.Warehouse store in await db.Warehouses.Where(w => w.KitchenId == @event.KitchenId && w.IsActive).ToListAsync(ct))
        {
            store.Deactivate();
        }
    }
}

/// <summary>SE-A1 (N6): a season was activated - the kitchen's store(s) are reactivated if inactive.
/// Idempotent; stages only.</summary>
internal sealed class KitchenSeasonActivatedHandler(InventoryDbContext db) : IIntegrationEventHandler<KitchenSeasonActivated>
{
    public async Task HandleAsync(KitchenSeasonActivated @event, CancellationToken ct)
    {
        foreach (Domain.Warehouses.Warehouse store in await db.Warehouses.Where(w => w.KitchenId == @event.KitchenId && !w.IsActive).ToListAsync(ct))
        {
            store.Activate();
        }
    }
}
