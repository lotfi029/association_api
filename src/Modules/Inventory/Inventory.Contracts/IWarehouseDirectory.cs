namespace Inventory.Contracts;

/// <summary>
/// B1 (G1) - a read-only view of the warehouse catalogue for another module's own reference
/// lookup (Kitchen's <c>GET /api/kitchen/lookups/warehouses</c>, so a Cook who holds no
/// <c>Inventory.Warehouses.*</c> permission can still resolve warehouse names). Implemented
/// <c>internal</c> in <c>Inventory.Infrastructure</c>, queried <c>AsNoTracking</c>. Unlike
/// <see cref="IProductDirectory"/>/<c>Beneficiaries.Contracts.IFamilyDirectory</c>, there is no
/// search or ids-batch overload - the warehouse catalogue is always small enough to return whole,
/// unfiltered (both active and inactive; the caller greys out inactive rows using
/// <see cref="WarehouseRef.IsActive"/>).
/// </summary>
public interface IWarehouseDirectory
{
    Task<IReadOnlyList<WarehouseRef>> GetAllAsync(CancellationToken ct = default);

    /// <summary>KS-A1 (S2): <paramref name="kind"/> Main (default) | Kitchen | All.</summary>
    Task<IReadOnlyList<WarehouseRef>> GetAllAsync(string? kind, CancellationToken ct = default);

    /// <summary>The warehouse every need draft starts with (setting <c>Inventory.DefaultWarehouseId</c>), or null when none is
    /// set or the one set is no longer an active main warehouse.</summary>
    Task<WarehouseRef?> GetNeedsDefaultAsync(CancellationToken ct = default);
}

/// <summary>Production without kitchens: <see cref="IsKitchenStore"/> marks the one system kitchen store.</summary>
public sealed record WarehouseRef(Guid Id, string Code, string NameAr, bool IsActive, bool IsKitchenStore = false);
