namespace Kitchen.Contracts;

/// <summary>KLF (review M6): is a warehouse the default kitchen warehouse? Inventory refuses to deactivate it, so the store
/// retirement and the kitchen documents with no line never land on an inactive warehouse. Implemented <c>internal</c> in
/// <c>Kitchen.Infrastructure</c>, org-wide, <c>AsNoTracking</c>.</summary>
public interface IKitchenWarehouseReader
{
    Task<bool> IsDefaultAsync(Guid warehouseId, CancellationToken ct = default);

    /// <summary>PO-6S: is the warehouse on the active kitchen warehouses list («مخازن المطبخ»)? Kitchen purchase-order
    /// management (<c>Kitchen.Purchases.Manage</c>) is limited to these.</summary>
    Task<bool> IsKitchenWarehouseAsync(Guid warehouseId, CancellationToken ct = default);

    /// <summary>PO-6S: the active kitchen warehouses' ids (the kitchen purchase-order list).</summary>
    Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken ct = default);
}
