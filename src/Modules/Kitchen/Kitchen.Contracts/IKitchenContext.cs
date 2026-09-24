namespace Kitchen.Contracts;

/// <summary>
/// The signed-in employee's kitchen-staff scope, as seen by a handler - the Kitchen analogue of
/// <c>Inventory.Contracts.IWarehouseContext</c> (D-KIT-3), alongside
/// <c>BuildingBlocks.ICurrentUser</c>'s generic permission/authentication surface. Implemented as
/// <c>KitchenContext</c> in <c>Kitchen.Infrastructure</c>, registered scoped (per request) -
/// reading <c>kit.KitchenStaff</c> for the caller's employee id once per request, the identical
/// per-request-read shape <c>IWarehouseContext</c>'s own doc comment explains (no thick-client
/// heartbeat cache needed - this repo already revalidates the security stamp on every request).
/// </summary>
public interface IKitchenContext
{
    /// <summary>Kitchens this employee is staff of (<c>kit.KitchenStaff</c> rows for their id).
    /// Empty for an employee who is staff of none.</summary>
    IReadOnlyCollection<Guid> StaffedKitchenIds { get; }

    /// <summary>True when the caller holds <c>Kitchen.Kitchens.ViewAll</c> - read-only, mirroring
    /// <c>IWarehouseContext.HasAllWarehouses</c>'s own reasoning exactly.</summary>
    bool HasAllKitchens { get; }

    /// <summary>True when the caller holds <c>Kitchen.Kitchens.OperateAll</c> - the distinct
    /// cross-kitchen WRITE grant, mirroring <c>IWarehouseContext.CanOperateAllWarehouses</c>.</summary>
    bool CanOperateAllKitchens { get; }
}
