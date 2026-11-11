using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Warehouses;
using Inventory.Domain;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Settings;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.KitchenStores;

/// <summary>
/// <c>Inventory.Stock.View</c> OR <c>Kitchen.Store.View</c>. KS-A1 (S9): the kitchen-store overview -
/// the same numbers in the inventory module and the kitchen module. Only the stores the caller may see
/// (<c>ViewAllWarehouses</c>, or <see cref="IWarehouseContext.ScopedWarehouseIds"/>: kept, or seen from the
/// kitchen side); optionally one kitchen's. Per store: products in stock, low-stock count (the existing
/// minimum levels), batches expiring within <c>ExpiryWarningDays</c>, expired batches still holding stock,
/// open material requests from that kitchen (Submitted/PartiallyIssued, through
/// <see cref="IKitchenRequestReader"/>), and the last confirmed receipt date. The operate flags follow the
/// write guard's own rule for the live <c>KitchenStoreManagedFrom</c> mode.
/// </summary>
internal sealed class GetKitchenStoreOverviewHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, IKitchenDirectory kitchens, IKitchenRequestReader requests,
    IKitchenProductionReader production, TimeProvider timeProvider)
    : IQueryHandler<GetKitchenStoreOverviewQuery, KitchenStoreOverview>
{
    public async Task<Result<KitchenStoreOverview>> HandleAsync(GetKitchenStoreOverviewQuery query, CancellationToken ct = default)
    {
        KitchenStoreManagedFrom mode = await WarehouseScopeGuard.ManagedFromAsync(db, ct);

        IQueryable<Domain.Warehouses.Warehouse> storeQuery = db.Warehouses.Where(w => w.KitchenId != null);
        if (!warehouseContext.HasAllWarehouses)
        {
            storeQuery = storeQuery.Where(w => warehouseContext.ScopedWarehouseIds.Contains(w.Id));
        }

        if (query.KitchenId is { } kitchenId)
        {
            storeQuery = storeQuery.Where(w => w.KitchenId == kitchenId);
        }

        var stores = await storeQuery
            .OrderBy(w => w.Code).ThenBy(w => w.Id)
            .Select(w => new { w.Id, w.Code, w.NameAr, w.IsActive, KitchenId = w.KitchenId!.Value })
            .ToListAsync(ct);
        Guid[] storeIds = [.. stores.Select(s => s.Id)];

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        int warningDays = await InventorySettingsReader.GetIntAsync(db, SettingKeys.ExpiryWarningDays, 30, ct);
        DateOnly horizon = today.AddDays(warningDays);

        var stock = await db.Stock.ApplyWarehouseScope(warehouseContext)
            .Where(s => storeIds.Contains(s.WarehouseId) && s.Quantity > 0)
            .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new
            {
                s.WarehouseId,
                s.ProductId,
                s.BatchId,
                s.Quantity,
                b.ExpiryDate,
                // UOM: the minimum is in the product's default unit.
                DefaultUnit = db.Products.Any(p => p.Id == s.ProductId && p.UnitOfMeasureId == b.UnitOfMeasureId),
            })
            .ToListAsync(ct);

        var levels = await db.ProductStockLevels.AsNoTracking()
            .Where(l => storeIds.Contains(l.WarehouseId))
            .Select(l => new { l.WarehouseId, l.ProductId, l.MinimumQuantity })
            .ToListAsync(ct);

        // INV2-S4: a receipt is a Submitted Donation/Purchase stock entry into the store (review S4 K-5: not a return).
        Dictionary<Guid, DateOnly> lastReceipt = await db.StockEntries.ApplyWarehouseScope(warehouseContext)
            .Where(r => r.IsActive && (r.Purpose == StockEntryPurpose.Donation || r.Purpose == StockEntryPurpose.Purchase)
                && r.TargetWarehouseId != null && storeIds.Contains(r.TargetWarehouseId.Value)
                && r.Status == StockEntryStatus.Submitted)
            .GroupBy(r => r.TargetWarehouseId!.Value)
            .Select(g => new { WarehouseId = g.Key, Last = g.Max(r => r.PostingDate) })
            .ToDictionaryAsync(x => x.WarehouseId, x => x.Last, ct);


        // KS-A2: open purchase orders per store, and the kitchen orders still waiting for them.
        var purchaseOrders = await db.PurchaseOrders.ApplyWarehouseScope(warehouseContext)
            .Where(p => storeIds.Contains(p.WarehouseId)
                && (p.Status == PurchaseOrderStatus.Draft || p.Status == PurchaseOrderStatus.Sent || p.Status == PurchaseOrderStatus.PartiallyReceived))
            .Select(p => new { p.Id, p.WarehouseId })
            .ToListAsync(ct);
        IReadOnlyDictionary<Guid, int> awaitingByPo = await production.CountAwaitingPurchaseAsync([.. purchaseOrders.Select(p => p.Id)], ct);
        Guid[] kitchenIds = [.. stores.Select(s => s.KitchenId).Distinct()];
        Dictionary<Guid, string> kitchenNames = kitchenIds.Length == 0
            ? []
            : (await kitchens.GetAsync(kitchenIds, ct)).ToDictionary(k => k.Id, k => k.NameAr);
        // FIX-3 (C10): one grouped count instead of three queries per kitchen.
        IReadOnlyDictionary<Guid, int> openRequests = await requests.CountOpenAsync(kitchenIds, ct);

        List<KitchenStoreOverviewItem> items = [];
        foreach (var store in stores)
        {
            var rows = stock.Where(s => s.WarehouseId == store.Id).ToList();
            int lowStock = levels.Count(l => l.WarehouseId == store.Id
                && rows.Where(r => r.ProductId == l.ProductId && r.DefaultUnit).Sum(r => r.Quantity) < l.MinimumQuantity);
            bool inventorySide = warehouseContext.KeptWarehouseIds.Contains(store.Id) || warehouseContext.CanOperateAllWarehouses;
            bool kitchenSide = warehouseContext.KitchenSideOperableStoreIds.Contains(store.Id);

            items.Add(new KitchenStoreOverviewItem(
                store.Id, store.Code, store.NameAr, store.IsActive, store.KitchenId, kitchenNames.GetValueOrDefault(store.KitchenId),
                rows.Select(r => r.ProductId).Distinct().Count(),
                lowStock,
                rows.Count(r => r.ExpiryDate is { } e && e >= today && e <= horizon),
                rows.Count(r => r.ExpiryDate is { } e && e < today),
                openRequests.GetValueOrDefault(store.KitchenId),
                purchaseOrders.Count(p => p.WarehouseId == store.Id),
                purchaseOrders.Where(p => p.WarehouseId == store.Id).Sum(p => awaitingByPo.GetValueOrDefault(p.Id)),
                lastReceipt.TryGetValue(store.Id, out DateOnly last) ? last : null,
                inventorySide && mode is KitchenStoreManagedFrom.Inventory or KitchenStoreManagedFrom.Both,
                kitchenSide && mode is KitchenStoreManagedFrom.Kitchen or KitchenStoreManagedFrom.Both));
        }

        return Result.Success(new KitchenStoreOverview(
            mode.ToString(), items.Any(i => i.CanOperateFromInventory), items.Any(i => i.CanOperateFromKitchen), items));
    }
}
