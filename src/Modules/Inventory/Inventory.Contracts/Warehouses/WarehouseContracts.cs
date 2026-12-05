using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Warehouses;

/// <summary><see cref="IsKitchenStore"/> marks the one system kitchen store (D7). INV2-S8: <see cref="RequireReceiving"/>
/// (D2: a transfer into it waits in transit until received). D12: <see cref="CategoryId"/> / <see cref="CategoryNameAr"/>
/// replace the removed kitchen link; <see cref="OutsideMainStock"/> is the category's flag.</summary>
public sealed record WarehouseSummary(
    Guid Id, string Code, string NameAr, string WarehouseType, string? Address, string? Notes, bool IsActive,
    bool IsKitchenStore, bool RequireReceiving, Guid? FundId, string? FundNameAr,
    Guid CategoryId, string? CategoryNameAr, bool OutsideMainStock);

/// <summary>KS-A1 (S2): <paramref name="Kind"/> Main (default) | Kitchen | All; <paramref name="CategoryId"/> narrows to one
/// category (D12 - an "outside main stock" category's warehouses show only when it is named or the kind is All).</summary>
public sealed record GetWarehousesQuery(bool IncludeInactive, string? Kind = null, Guid? CategoryId = null) : IQuery<IReadOnlyList<WarehouseSummary>>;

/// <summary>B1 (G3), redesigned per the plan review's B1-4 correction: a bare <c>{ids[]}</c> shape
/// would force the client into a second call the caller's own role might not be permitted to make.
/// Shared shape name, deliberately duplicated (not referenced) in <c>Kitchen.Contracts</c> as its
/// own <c>ScopeItem</c> - this codebase's own no-Contracts-references-Contracts rule leaves no
/// other option, matching <c>WarehouseKeeperItem</c>/<c>KitchenStaffItem</c>'s own precedent of
/// never sharing a DTO type across modules.</summary>
/// <summary>B1.1-2: <see cref="CanOperate"/> - KL-A6: always true for a signed-in caller (keepers removed).</summary>
public sealed record ScopeItem(Guid Id, string? Code, string NameAr, bool IsActive, bool CanOperate, bool IsKitchenStore = false);

/// <summary>Both flags come straight from <c>IWarehouseContext</c> - KL-A6: always true (keepers removed).</summary>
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
