using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Warehouses;

/// <summary><see cref="IsKitchenStore"/> marks the one system kitchen store (D7). INV2-S8: <see cref="RequireReceiving"/>
/// (D2: a transfer into it waits in transit until received). D12: <see cref="CategoryId"/> / <see cref="CategoryNameAr"/>
/// replace the removed kitchen link; <see cref="OutsideMainStock"/> is the category's flag.</summary>
public sealed record WarehouseSummary(
    Guid Id, string Code, string NameAr, string WarehouseType, string? Address, string? Notes, bool IsActive,
    bool IsKitchenStore, bool RequireReceiving, Guid? FundId, string? FundNameAr,
    Guid CategoryId, string? CategoryNameAr, bool OutsideMainStock);

/// <summary>B1: <see cref="EmployeeNumber"/>/<see cref="FullNameAr"/> appended at the end (never
/// inserted), resolved through <c>Hr.Contracts.IEmployeeDirectory</c> in one batch call per
/// response - a stale/missing employee id (the 15-minute permission-staleness class of issue,
/// or a deleted employee) falls back to <see cref="string.Empty"/> for both.</summary>
public sealed record WarehouseKeeperItem(Guid EmployeeId, DateOnly AssignedOn, string EmployeeNumber, string FullNameAr);

/// <summary>KS-A1 (S2): <paramref name="Kind"/> Main (default) | Kitchen | All; <paramref name="CategoryId"/> narrows to one
/// category (D12 - an "outside main stock" category's warehouses show only when it is named or the kind is All).</summary>
public sealed record GetWarehousesQuery(bool IncludeInactive, string? Kind = null, Guid? CategoryId = null) : IQuery<IReadOnlyList<WarehouseSummary>>;

/// <summary>B1 (G3), redesigned per the plan review's B1-4 correction: a bare <c>{ids[]}</c> shape
/// would force the client into a second call the caller's own role might not be permitted to make.
/// Shared shape name, deliberately duplicated (not referenced) in <c>Kitchen.Contracts</c> as its
/// own <c>ScopeItem</c> - this codebase's own no-Contracts-references-Contracts rule leaves no
/// other option, matching <c>WarehouseKeeperItem</c>/<c>KitchenStaffItem</c>'s own precedent of
/// never sharing a DTO type across modules.</summary>
/// <summary>B1.1-2: <see cref="CanOperate"/> is true when the caller holds
/// <c>Warehouses.OperateAll</c>, or keeps this specific warehouse - the per-item counterpart to
/// <see cref="MyWarehouseScope.CanOperateAll"/> for a caller who can VIEW every warehouse
/// (<c>Stock.ViewAllWarehouses</c>) without being able to WRITE to all of them.</summary>
public sealed record ScopeItem(Guid Id, string? Code, string NameAr, bool IsActive, bool CanOperate, bool IsKitchenStore = false);

/// <summary><see cref="CanOperateAll"/> is distinct from <see cref="HasAll"/> (an InventoryManager
/// can view every warehouse via <c>Inventory.Stock.ViewAllWarehouses</c> without necessarily holding
/// the separate <c>Inventory.Warehouses.OperateAll</c> write grant) - both come straight from
/// <c>IWarehouseContext</c>, never re-derived.</summary>
public sealed record MyWarehouseScope(bool HasAll, bool CanOperateAll, IReadOnlyList<ScopeItem> Warehouses);

/// <summary>KS-A1 (S2): <paramref name="Kind"/> Main (default) | Kitchen | All.</summary>
public sealed record GetMyWarehouseScopeQuery(string? Kind = null) : IQuery<MyWarehouseScope>;

/// <summary>D12: <paramref name="CategoryId"/> is required. J (D-6, R7): <paramref name="Code"/> is obsolete - optional and
/// ignored; the server generates <c>WH-0001</c>. No fund = the General fund.</summary>
public sealed record CreateWarehouseCommand(
    string? Code, string NameAr, string WarehouseType, string? Address, string? Notes, Guid CategoryId, Guid? FundId = null) : ICommand<Guid>;

/// <summary>D12: <paramref name="CategoryId"/> is required; an inactive category the warehouse already has stays allowed.
/// J (R7): <c>Code</c> is obsolete - optional and ignored; a warehouse's code never changes.</summary>
public sealed record UpdateWarehouseCommand(
    Guid Id, string? Code, string NameAr, string WarehouseType, string? Address, string? Notes, Guid CategoryId, Guid? FundId = null) : ICommand;

public sealed record SetWarehouseActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record GetWarehouseKeepersQuery(Guid WarehouseId) : IQuery<IReadOnlyList<WarehouseKeeperItem>>;

public sealed record AssignWarehouseKeeperCommand(Guid WarehouseId, Guid EmployeeId) : ICommand;

public sealed record RemoveWarehouseKeeperCommand(Guid WarehouseId, Guid EmployeeId) : ICommand;
