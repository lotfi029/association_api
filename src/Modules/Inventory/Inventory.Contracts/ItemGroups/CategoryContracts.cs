using BuildingBlocks.Messaging;

namespace Inventory.Contracts.ItemGroups;

/// <summary>CAT: <c>Level</c> is 1 for a top-level category; <c>PathAr</c> is «أغذية / حبوب / أرز».</summary>
public sealed record ItemGroupSummary(Guid Id, string NameAr, Guid? ParentId, bool IsActive, int Level, string PathAr);

public sealed record GetItemGroupsQuery(bool IncludeInactive) : IQuery<IReadOnlyList<ItemGroupSummary>>;

public sealed record CreateItemGroupCommand(string NameAr, Guid? ParentId) : ICommand<Guid>;

public sealed record UpdateItemGroupCommand(Guid Id, string NameAr, Guid? ParentId) : ICommand;

public sealed record SetItemGroupActiveCommand(Guid Id, bool IsActive) : ICommand;
