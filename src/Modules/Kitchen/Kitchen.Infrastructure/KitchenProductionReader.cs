using Kitchen.Contracts;
using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure;

/// <summary>KS-A2: the counts behind the kitchen-store overview's <c>OrdersAwaitingPurchase</c>. The
/// caller (Inventory's overview handler) has already narrowed to the stores it may see and passes only
/// those stores' purchase-order ids - the same "caller already scoped it" shape as
/// <see cref="KitchenRequestReader"/>; nothing here is meant to be kitchen-scoped. Per-method pragma.</summary>
internal sealed class KitchenProductionReader(KitchenDbContext db) : IKitchenProductionReader
{
#pragma warning disable AMS0002 // counts by purchase-order ids the caller already scoped to its visible stores - see class doc comment
    public async Task<IReadOnlyDictionary<Guid, int>> CountAwaitingPurchaseAsync(IReadOnlyCollection<Guid> purchaseOrderIds, CancellationToken ct = default)
    {
        if (purchaseOrderIds.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        return await db.ProductionOrders.AsNoTracking()
            .Where(o => o.Status == ProductionOrderStatus.AwaitingPurchase && o.PurchaseOrderId != null && purchaseOrderIds.Contains(o.PurchaseOrderId!.Value))
            .GroupBy(o => o.PurchaseOrderId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, ct);
    }
#pragma warning restore AMS0002
}
