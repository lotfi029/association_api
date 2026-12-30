using BuildingBlocks;
using Inventory.Application.Features.Purchasing;
using Inventory.Contracts;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Waiting;

/// <summary>Kind 15: the orders whose goods are due today or late (<see cref="OrderDelivery"/>), called by their supplier. The orders of
/// the kitchen are not among them: they wait as kind 26, from their confirmation.</summary>
internal sealed class OrderDeliveryWaiting(
    InventoryDbContext db, IWarehouseContext warehouses, IPurchaseOrderDirectory directory, ISupplierDirectory suppliers, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [InventoryKinds.PurchaseOrderDelivery];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        var due = await OrderDelivery.WhereDue(db.PurchaseOrders.ApplyWarehouseScope(warehouses), today)
            .Select(p => new { p.Id, p.Number, p.Status, p.SupplierId, p.RequestedDeliveryDate })
            .ToListAsync(ct);
        if (due.Count == 0)
        {
            return [];
        }

        HashSet<Guid> ofTheKitchen = [.. (await directory.ListOpenForKitchenAsync(ct)).Select(p => p.Id)];
        due.RemoveAll(p => ofTheKitchen.Contains(p.Id));
        Dictionary<Guid, string> names = await PurchaseOrderReads.SupplierNamesAsync(suppliers, due.Select(p => p.SupplierId), ct);

        return [.. due.Select(p => new WaitingRecord(
            InventoryKinds.PurchaseOrderDelivery, p.Id, p.SupplierId is { } supplier ? names.GetValueOrDefault(supplier, p.Number) : p.Number,
            [InventoryPermissions.PurchaseOrders.Manage], p.RequestedDeliveryDate,
            OrderDelivery.IsLate(p.Status, p.RequestedDeliveryDate, today) ? WaitingStage.Late : WaitingStage.OnTheDay))];
    }
}
