namespace Inventory.Contracts;

/// <summary>
/// The caller's warehouse scope, as seen by a handler. Since KL-A6 (2026-12-05, owner: warehouse keepers
/// removed) the request implementation answers "every warehouse" - the route's permission is the only
/// gate. A narrower implementation is still possible: the kitchen's stock contract passes one naming only
/// the warehouses its document touches (<see cref="KeptWarehouseIds"/>, <see cref="HasAllWarehouses"/> false).
/// </summary>
public interface IWarehouseContext
{
    /// <summary>Warehouses the caller may operate when <see cref="CanOperateAllWarehouses"/> is false.</summary>
    IReadOnlyCollection<Guid> KeptWarehouseIds { get; }

    /// <summary>True when the caller sees every warehouse (the request context: always).</summary>
    bool HasAllWarehouses { get; }

    /// <summary>True when the caller operates every warehouse (the request context: always).</summary>
    bool CanOperateAllWarehouses { get; }

    /// <summary>The warehouses a list is narrowed to when <see cref="HasAllWarehouses"/> is false.</summary>
    IReadOnlyCollection<Guid> ScopedWarehouseIds { get; }
}
