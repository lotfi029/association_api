using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Kitchens;

public sealed record KitchenSummary(Guid Id, string NameAr, string? NameEn, string? Location, bool IsActive);

/// <summary>B1: <see cref="EmployeeNumber"/>/<see cref="FullNameAr"/> appended at the end (never
/// inserted), resolved through <c>Hr.Contracts.IEmployeeDirectory</c> in one batch call per
/// response - a stale/missing employee id falls back to <see cref="string.Empty"/> for both.</summary>
public sealed record KitchenStaffItem(Guid EmployeeId, DateOnly AssignedOn, string EmployeeNumber, string FullNameAr);

public sealed record GetKitchensQuery(bool IncludeInactive) : IQuery<IReadOnlyList<KitchenSummary>>;

/// <summary>B1 (G3). Kitchen's own locally-declared duplicate of Inventory's identically-shaped
/// <c>Inventory.Contracts.Warehouses.ScopeItem</c> - this codebase's own no-Contracts-references-
/// Contracts rule leaves no other option; <see cref="ScopeItem.Code"/> is always <c>null</c> here,
/// since <see cref="KitchenSummary"/> has no code field. B1.1-2: <see cref="CanOperate"/> is true
/// when the caller holds <c>Kitchens.OperateAll</c>, or is staff of this specific kitchen.</summary>
public sealed record ScopeItem(Guid Id, string? Code, string NameAr, bool IsActive, bool CanOperate);

/// <summary>Mirrors <c>Inventory.Contracts.Warehouses.MyWarehouseScope</c> exactly - see that
/// type's own doc comment for why <see cref="CanOperateAll"/> is distinct from
/// <see cref="HasAll"/>.</summary>
public sealed record MyKitchenScope(bool HasAll, bool CanOperateAll, IReadOnlyList<ScopeItem> Kitchens);

public sealed record GetMyKitchenScopeQuery : IQuery<MyKitchenScope>;

public sealed record CreateKitchenCommand(string NameAr, string? NameEn, string? Location) : ICommand<Guid>;

public sealed record UpdateKitchenCommand(Guid Id, string NameAr, string? NameEn, string? Location) : ICommand;

public sealed record SetKitchenActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record GetKitchenStaffQuery(Guid KitchenId) : IQuery<IReadOnlyList<KitchenStaffItem>>;

public sealed record AssignKitchenStaffCommand(Guid KitchenId, Guid EmployeeId) : ICommand;

public sealed record RemoveKitchenStaffCommand(Guid KitchenId, Guid EmployeeId) : ICommand;
