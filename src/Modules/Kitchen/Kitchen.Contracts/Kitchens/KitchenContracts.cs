using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Kitchens;

public sealed record KitchenSummary(Guid Id, string NameAr, string? Location, bool IsActive);

public sealed record GetKitchensQuery(bool IncludeInactive) : IQuery<IReadOnlyList<KitchenSummary>>;

/// <summary>B1 (G3). Kitchen's own locally-declared duplicate of Inventory's identically-shaped
/// <c>Inventory.Contracts.Warehouses.ScopeItem</c> - this codebase's own no-Contracts-references-
/// Contracts rule leaves no other option; <see cref="ScopeItem.Code"/> is always <c>null</c> here,
/// since <see cref="KitchenSummary"/> has no code field. KST: <see cref="CanOperate"/> is always
/// true (no kitchen staff - every caller works in every kitchen).</summary>
public sealed record ScopeItem(Guid Id, string? Code, string NameAr, bool IsActive, bool CanOperate);

/// <summary>Mirrors <c>Inventory.Contracts.Warehouses.MyWarehouseScope</c> exactly - see that
/// type's own doc comment for why <see cref="CanOperateAll"/> is distinct from
/// <see cref="HasAll"/>.</summary>
public sealed record MyKitchenScope(bool HasAll, bool CanOperateAll, IReadOnlyList<ScopeItem> Kitchens);

public sealed record GetMyKitchenScopeQuery : IQuery<MyKitchenScope>;

public sealed record CreateKitchenCommand(string NameAr, string? Location) : ICommand<Guid>;

public sealed record UpdateKitchenCommand(Guid Id, string NameAr, string? Location) : ICommand;

public sealed record SetKitchenActiveCommand(Guid Id, bool IsActive) : ICommand;
