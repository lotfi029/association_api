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
    /// ever seeds a role that holds both.
    /// <para>
    /// <b>Read-only (INV-FIX-1/H2/D2).</b> This grants visibility across every warehouse's stock
    /// and documents, never the right to act (confirm, dispatch, adjust, ...) in one the caller
    /// does not keep - see <see cref="CanOperateAllWarehouses"/> for the write-side grant.
    /// </para>
    /// </summary>
    bool HasAllWarehouses { get; }

    /// <summary>INV-FIX-1/H2/D2. True when the caller holds
    /// <c>Inventory.Warehouses.OperateAll</c> - the distinct cross-warehouse WRITE grant.
    /// <c>OperateAll</c> is <c>ImpliedBy</c> <see cref="HasAllWarehouses"/>'s own permission, so
    /// every holder of this is also a holder of that, but not the reverse: a keeper of warehouse A
    /// who is separately granted <c>ViewAllWarehouses</c> to look at warehouse B's stock does not,
    /// by that grant alone, gain the right to confirm or dispatch anything in B.</summary>
    bool CanOperateAllWarehouses { get; }

    /// <summary>KS-A1 (S7): the warehouses a list is narrowed to when the caller does not see every
    /// warehouse - the kept ones, plus the kitchen stores the caller may VIEW from the kitchen side
    /// (<c>Kitchen.Store.View</c> and the store's kitchen in their kitchen scope; <c>Kitchen.Kitchens.ViewAll</c>
    /// means every kitchen). Every <c>ApplyWarehouseScope</c> overload and the read guard use this.</summary>
    IReadOnlyCollection<Guid> ScopedWarehouseIds { get; }

    /// <summary>KS-A1 (S7): kitchen stores the caller may OPERATE from the kitchen side
    /// (<c>Kitchen.Store.Operate</c> plus kitchen scope, or <c>Kitchen.Kitchens.OperateAll</c>). Whether
    /// that side may write at all depends on the <c>KitchenStoreManagedFrom</c> setting - see
    /// <c>WarehouseScopeGuard.EnsureWarehouseWritableAsync</c>.</summary>
    IReadOnlyCollection<Guid> KitchenSideOperableStoreIds { get; }
}
