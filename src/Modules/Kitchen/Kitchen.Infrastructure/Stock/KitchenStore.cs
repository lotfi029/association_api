using Inventory.Contracts.Kitchen;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Kitchens;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Infrastructure.Stock;

/// <summary>KV2 (BRD KC-5, R1): the kitchen's one store warehouse. Read from the kitchen row; when it isn't recorded yet, asked of
/// Inventory (<see cref="IKitchenStockPosting.GetStoreAsync"/>) and written back to <see cref="KitchenSite.StoreWarehouseId"/>.
/// No store → 409 <c>KitchenStock.StoreMissing</c>.</summary>
internal static class KitchenStore
{
    public static async Task<Result<Guid>> ResolveAsync(KitchenDbContext db, IKitchenStockPosting stock, Guid kitchenId, CancellationToken ct)
    {
        KitchenSite? kitchen = await db.Kitchens.FirstOrDefaultAsync(k => k.Id == kitchenId, ct);
        if (kitchen is null)
        {
            return KitchenErrors.NotFound;
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(kitchenId, ct);
        if (store is null || !store.IsActive)
        {
            return SupplyErrors.StoreMissing;
        }

        if (kitchen.StoreWarehouseId != store.WarehouseId)
        {
            kitchen.SetStore(store.WarehouseId);
        }

        return store.WarehouseId;
    }
}
