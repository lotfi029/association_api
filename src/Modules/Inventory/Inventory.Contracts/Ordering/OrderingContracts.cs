using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Ordering;

/// <summary>J (D-7): one row of a reorder - the row and its new display order (≥ 1).</summary>
public sealed record ReorderItem(Guid Id, int SortOrder);

/// <summary>J (D-7): <c>PUT /api/inventory/{uoms|item-groups|item-attributes}/reorder</c> and
/// <c>PUT /api/inventory/item-attributes/{id}/values/reorder</c>. <see cref="Lookup"/> is set by the endpoint
/// (Units, ItemGroups, ItemAttributes, AttributeValues); <see cref="ScopeId"/> is the attribute for values.</summary>
public sealed record ReorderLookupCommand(string Lookup, Guid? ScopeId, IReadOnlyList<ReorderItem> Items) : ICommand;
