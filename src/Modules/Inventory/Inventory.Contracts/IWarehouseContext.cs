namespace Inventory.Contracts;

/// <summary>
/// The signed-in employee's warehouse-keeper scope, as seen by a handler - the Inventory-specific
/// analogue of <c>Hr.Contracts.IEmployeeContext</c>, alongside <c>BuildingBlocks.ICurrentUser</c>'s
/// generic permission/authentication surface (design doc §6, ADR-INV-002: Inventory owns this
/// abstraction rather than adding a warehouse concept to shared contracts). Implemented as
/// <c>WarehouseContext</c> in <c>Inventory.Infrastructure</c>, registered scoped (per request) -
/// reading <c>inv.WarehouseKeepers</c> for the caller's employee id once per request. This is a
/// deliberate divergence from WBF's own snapshot-plus-60-second-heartbeat cache (a thick-client
/// concern): this repo already revalidates the security stamp on every request (SEC-1/A2), so a
/// per-request read is simpler and strictly fresher.
/// </summary>
public interface IWarehouseContext
{
    /// <summary>Warehouses this employee keeps (<c>inv.WarehouseKeepers</c> rows for their id).
    /// Empty for an employee who keeps none.</summary>
    IReadOnlyCollection<Guid> KeptWarehouseIds { get; }

    /// <summary>True when the caller holds <c>Inventory.Stock.ViewAllWarehouses</c>. Unlike
    /// <c>IEmployeeContext.IsScopeLimitedFor</c>, this does not further ask "is that grant only
    /// through a scope-limiting role" - no such role exists in this module yet (the Storekeeper
    /// role, N9, is deliberately never granted this permission by design, since it is the org-wide
    /// escape hatch keepers are not meant to hold). Record this simplification if a future session
    /// ever seeds a role that holds both.</summary>
    bool HasAllWarehouses { get; }
}
