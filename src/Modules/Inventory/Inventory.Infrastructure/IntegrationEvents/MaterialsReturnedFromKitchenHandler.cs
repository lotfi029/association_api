using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Inventory.Domain.KitchenIssues;
using Kitchen.Contracts.Events;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.IntegrationEvents;

/// <summary>K6b (D-KIT-17/18). The second real <see cref="IIntegrationEventHandler{T}"/> consumer
/// in this codebase, symmetric with K5's own <c>MaterialsIssuedToKitchenHandler</c> but on
/// Inventory's own receiving side. Creates one Pending <see cref="KitchenReturnReceipt"/> per
/// warehouse the return's own lines touch - idempotently: the unique index on
/// <c>(SourceReturnId, WarehouseId)</c> (K1's own migration) is checked before insert, so a
/// re-delivery of the same event (the shared inbox's own dedupe failing open, or a manual replay)
/// never creates a duplicate receipt for a warehouse this handler already created one for.
/// <para>
/// <b>AMS0002-exempt, per-method</b> - reads/writes <c>DbSet&lt;KitchenReturnReceipt&gt;</c> (a
/// warehouse-scoped type since K1) with no <c>ApplyWarehouseScope</c>/
/// <c>EnsureWarehouseWritableAsync</c> call - a system-authored reaction to an event that already
/// passed every gate on the Kitchen side, the same shape as K5's own
/// <c>MaterialsIssuedToKitchenHandler</c>. Inventory's own non-handler-helper AMS0002 list gains
/// its first entry here.
/// </para>
/// </summary>
internal sealed class MaterialsReturnedFromKitchenHandler(InventoryDbContext db) : IIntegrationEventHandler<MaterialsReturnedFromKitchen>
{
#pragma warning disable AMS0002 // system-authored reaction to an already-gated event, not a caller-driven request - see class doc comment above
    public async Task HandleAsync(MaterialsReturnedFromKitchen @event, CancellationToken ct)
    {
        foreach (IGrouping<Guid, MaterialsReturnedFromKitchenLine> warehouseGroup in @event.Lines.GroupBy(l => l.WarehouseId))
        {
            Guid warehouseId = warehouseGroup.Key;

            bool alreadyExists = await db.KitchenReturnReceipts
                .AnyAsync(r => r.SourceReturnId == @event.ReturnId && r.WarehouseId == warehouseId, ct);
            if (alreadyExists)
            {
                continue;
            }

            string number = await DocumentNumbering.NextAsync(db, "krr_number_seq", "KRR", 6, ct);
            KitchenReturnReceipt receipt = KitchenReturnReceipt.Create(number, warehouseId, @event.KitchenId, @event.ReturnId, @event.ReturnNumber).ValueOrThrow();
            db.KitchenReturnReceipts.Add(receipt);

            foreach (MaterialsReturnedFromKitchenLine line in warehouseGroup)
            {
                db.KitchenReturnReceiptItems.Add(KitchenReturnReceiptItem.Create(receipt.Id, line.ProductId, line.BatchId, line.Quantity).ValueOrThrow());
            }
        }
    }
#pragma warning restore AMS0002
}
