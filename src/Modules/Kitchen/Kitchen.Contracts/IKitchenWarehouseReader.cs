namespace Kitchen.Contracts;

/// <summary>KLF (review M6): is a warehouse the default kitchen warehouse? Inventory refuses to deactivate it, so the store
/// retirement and the kitchen documents with no line never land on an inactive warehouse. Implemented <c>internal</c> in
/// <c>Kitchen.Infrastructure</c>, org-wide, <c>AsNoTracking</c>.</summary>
public interface IKitchenWarehouseReader
{
    Task<bool> IsDefaultAsync(Guid warehouseId, CancellationToken ct = default);
}
