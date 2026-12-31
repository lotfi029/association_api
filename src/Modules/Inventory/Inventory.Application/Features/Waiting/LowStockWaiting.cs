using Inventory.Application.Features.Reports;
using Inventory.Contracts;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Inventory.Application.Features.Waiting;

/// <summary>Kind 11: the items of «أصناف تحت حد الطلب», by the report's own rule. An item low in two warehouses waits once: «شراء» orders
/// for both.</summary>
internal sealed class LowStockWaiting(InventoryDbContext db, IWarehouseContext warehouses) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [InventoryKinds.LowStock];

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default) =>
    [
        .. (await LowStock.RowsAsync(db, warehouses, warehouseId: null, ct))
            .DistinctBy(row => row.ItemId)
            .Select(row => new WaitingRecord(InventoryKinds.LowStock, row.ItemId, row.ItemNameAr, [InventoryPermissions.PurchaseOrders.Manage])),
    ];
}
