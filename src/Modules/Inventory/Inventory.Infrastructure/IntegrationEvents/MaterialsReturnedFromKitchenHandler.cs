using BuildingBlocks;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Inventory.Domain.Enums;
using Inventory.Domain.StockEntries;
using Kitchen.Contracts.Events;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.IntegrationEvents;

/// <summary>K6b (D-KIT-17/18), INV2-S4: a kitchen material return becomes one system Draft stock entry (Receipt /
/// KitchenReturn, plan §2.2) per warehouse its lines touch, received later through <c>stock-entries/{id}/receive</c>.
/// Idempotent: an existing live entry for (KitchenMaterialReturn, return id, warehouse) is skipped - the unique index
/// <c>UX_StockEntries_ExternalRef_Live</c> backs the check (the old <c>(SourceReturnId, WarehouseId)</c> index).
/// <para>
/// <b>AMS0002-exempt, per-method</b>: a system-authored reaction to an event that already passed every gate on the Kitchen
/// side (Inventory's non-handler list).
/// </para>
/// </summary>
internal sealed class MaterialsReturnedFromKitchenHandler(InventoryDbContext db, TimeProvider timeProvider) : IIntegrationEventHandler<MaterialsReturnedFromKitchen>
{
#pragma warning disable AMS0002 // system-authored reaction to an already-gated event, not a caller-driven request - see class doc comment above
    public async Task HandleAsync(MaterialsReturnedFromKitchen @event, CancellationToken ct)
    {
        foreach (IGrouping<Guid, MaterialsReturnedFromKitchenLine> warehouseGroup in @event.Lines.GroupBy(l => l.WarehouseId))
        {
            Guid warehouseId = warehouseGroup.Key;

            bool alreadyExists = await db.StockEntries.AnyAsync(e => e.ExternalRefType == StockEntry.KitchenMaterialReturnRef
                && e.ExternalRefId == @event.ReturnId && e.TargetWarehouseId == warehouseId && e.IsActive && e.Status != StockEntryStatus.Cancelled, ct);
            if (alreadyExists)
            {
                continue;
            }

            string number = await DocumentNumbering.NextAsync(db, DocumentNumbering.StockEntrySequences.In, "IN", 6, "-", ct);
            StockEntryHeader header = new(
                StockEntryType.Receipt, StockEntryPurpose.KitchenReturn, OrganizationCalendar.Today(timeProvider), null, warehouseId, null, null, null,
                @event.KitchenId, null, null, null, null, null, null, null, @event.ReturnNumber, null);
            StockEntry entry = StockEntry.CreateBySystem(number, header).ValueOrThrow();
            entry.LinkExternal(StockEntry.KitchenMaterialReturnRef, @event.ReturnId, @event.ReturnNumber);
            db.StockEntries.Add(entry);

            int lineNo = 0;
            foreach (MaterialsReturnedFromKitchenLine line in warehouseGroup)
            {
                // UOM: the line is in the unit of the batch it goes back into.
                Guid unitId = await db.ProductBatches.Where(b => b.Id == line.BatchId).Select(b => b.UnitOfMeasureId).FirstAsync(ct);
                db.StockEntryItems.Add(StockEntryItem.Create(
                    entry.Id, ++lineNo, line.ProductId, line.Quantity, line.BatchId, false, null, null, null, null, null, unitId).ValueOrThrow());
            }
        }
    }
#pragma warning restore AMS0002
}
