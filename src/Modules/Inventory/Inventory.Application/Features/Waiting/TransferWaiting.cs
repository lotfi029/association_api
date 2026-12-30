using Inventory.Contracts;
using Inventory.Domain.Documents;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Inventory.Application.Features.Waiting;

/// <summary>Kind 12: the transfers on their way, as «المستندات» lists them. One to a kitchen warehouse also waits for who receives for the
/// kitchen. A transfer is called by its two warehouses.</summary>
internal sealed class TransferWaiting(InventoryDbContext db, IWarehouseContext warehouses, IKitchenWarehouseReader kitchenWarehouses) : IWaitingSource
{
    private static readonly string[] Store = [InventoryPermissions.StockEntries.Receive];
    private static readonly string[] StoreOrKitchen = [InventoryPermissions.StockEntries.Receive, KitchenPermissions.Deliveries.Receive];

    public IReadOnlyList<int> Kinds => [InventoryKinds.TransferToReceive];

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        IReadOnlyList<Guid> kitchenIds = await kitchenWarehouses.GetIdsAsync(ct);
        var transfers = await db.StockDocuments.ApplyWarehouseScope(warehouses)
            .Where(d => d.IsActive && d.DocType == DocType.StockTransfer && d.Status == DocStatus.InTransit)
            .Select(d => new
            {
                d.Id,
                From = db.Warehouses.Where(w => w.Id == d.SourceWarehouseId).Select(w => w.NameAr).FirstOrDefault(),
                To = db.Warehouses.Where(w => w.Id == d.TargetWarehouseId).Select(w => w.NameAr).FirstOrDefault(),
                ToKitchen = db.Warehouses.Any(w => w.Id == d.TargetWarehouseId && (w.IsKitchenStore || kitchenIds.Contains(w.Id))),
            })
            .ToListAsync(ct);

        return [.. transfers.Select(t => new WaitingRecord(
            InventoryKinds.TransferToReceive, t.Id, $"من {t.From ?? "—"} إلى {t.To ?? "—"}", t.ToKitchen ? StoreOrKitchen : Store))];
    }
}
