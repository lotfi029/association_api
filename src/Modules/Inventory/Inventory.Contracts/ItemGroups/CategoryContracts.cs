using BuildingBlocks.Messaging;

namespace Inventory.Contracts.ItemGroups;

/// <summary>CAT: <c>Level</c> is 1 for a top-level category; <c>PathAr</c> is «أغذية / حبوب / أرز».</summary>
/// J: <c>Code</c> is server-generated (GRP-0001), appended.
public sealed record ItemGroupSummary(Guid Id, string NameAr, Guid? ParentId, bool IsActive, int Level, string PathAr, string Code, int SortOrder);

public sealed record GetItemGroupsQuery(bool IncludeInactive) : IQuery<IReadOnlyList<ItemGroupSummary>>;

/// J: <c>SortOrder</c> null = max + 1 among the parent's children.
public sealed record CreateItemGroupCommand(string NameAr, Guid? ParentId, int? SortOrder = null) : ICommand<Guid>;

/// J: <c>SortOrder</c> null = unchanged (a move to another parent takes max + 1 there).
public sealed record UpdateItemGroupCommand(Guid Id, string NameAr, Guid? ParentId, int? SortOrder = null) : ICommand;

public sealed record SetItemGroupActiveCommand(Guid Id, bool IsActive) : ICommand;
