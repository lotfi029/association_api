using Inventory.Contracts;

namespace Inventory.Infrastructure.Access;

/// <summary>N2, made permission-only by KL-A6 (2026-12-05): warehouse keepers are gone, so every holder of
/// an inventory permission sees and operates every warehouse. The route permission is the gate; this
/// context answers "all" so every <c>ApplyWarehouseScope</c> overload passes through and every by-id gate
/// only checks that the warehouse exists. The names stay so the AMS0002 gates keep working.</summary>
internal sealed class WarehouseContext : IWarehouseContext
{
    public IReadOnlyCollection<Guid> KeptWarehouseIds => [];

    public bool HasAllWarehouses => true;

    public bool CanOperateAllWarehouses => true;

    public IReadOnlyCollection<Guid> ScopedWarehouseIds => [];
}
