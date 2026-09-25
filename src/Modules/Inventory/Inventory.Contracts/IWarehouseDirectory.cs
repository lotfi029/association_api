namespace Inventory.Contracts;

/// <summary>
/// B1 (G1) - a read-only view of the warehouse catalogue for another module's own reference
/// lookup (Kitchen's <c>GET /api/kitchen/lookups/warehouses</c>, so a Cook who holds no
/// <c>Inventory.Warehouses.*</c> permission can still resolve warehouse names). Implemented
/// <c>internal</c> in <c>Inventory.Infrastructure</c>, queried <c>AsNoTracking</c>. Unlike
/// <see cref="IProductDirectory"/>/<c>Beneficiaries.Contracts.IBeneficiaryDirectory</c>, there is no
/// search or ids-batch overload - the warehouse catalogue is always small enough to return whole,
/// unfiltered (both active and inactive; the caller greys out inactive rows using
/// <see cref="WarehouseRef.IsActive"/>).
/// </summary>
public interface IWarehouseDirectory
{
    Task<IReadOnlyList<WarehouseRef>> GetAllAsync(CancellationToken ct = default);
}

public sealed record WarehouseRef(Guid Id, string Code, string NameAr, bool IsActive);
