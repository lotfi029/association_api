using Inventory.Contracts.Kitchen;
using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Infrastructure.Stock;

/// <summary>Production without kitchens (D7): the one kitchen store - a hidden system V3 warehouse
/// (<c>Warehouses.IsKitchenStore</c>), asked of Inventory (<see cref="IKitchenStockPosting.GetStoreAsync"/>).
/// No active store → 409 <c>KitchenStock.StoreMissing</c>.</summary>
internal static class KitchenStore
{
    public static async Task<Result<Guid>> ResolveAsync(IKitchenStockPosting stock, CancellationToken ct)
    {
        KitchenStoreInfo? store = await stock.GetStoreAsync(ct);
        return store is null || !store.IsActive ? SupplyErrors.StoreMissing : store.WarehouseId;
    }
}
