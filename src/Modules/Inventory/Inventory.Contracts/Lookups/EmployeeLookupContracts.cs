using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Lookups;

/// <summary>
/// B1. Inventory's own locally-declared employee-lookup shape - deliberately NOT shared with
/// Kitchen's identically-shaped <c>Kitchen.Contracts.Lookups.EmployeeLookupItem</c>, matching this
/// codebase's standing rule that no <c>*.Contracts</c> project references another module's
/// <c>*.Contracts</c> project. Each module's own <c>*.Application</c> handler maps
/// <c>Hr.Contracts.EmployeeDirectoryRef</c> into this type.
/// </summary>
public sealed record EmployeeLookupItem(Guid Id, string EmployeeNumber, string FullNameAr, bool IsActive);

/// <summary>Inventory.Warehouses.AssignKeeper - the assign-keeper screen's own candidate picker.
/// <paramref name="Take"/> is clamped to [1, 50] (default 20 when &lt;= 0), never rejected.</summary>
public sealed record GetWarehouseKeeperCandidatesQuery(string? Search, int Take) : IQuery<IReadOnlyList<EmployeeLookupItem>>;

/// <summary>Inventory.Warehouses.View - resolves the actor of a document (received/issued by, ...)
/// by id. No <see cref="EmployeeLookupItem.IsActive"/> filter (a former employee's name must still
/// resolve on an old document); capped at 200 ids by
/// <see cref="GetEmployeeNamesValidator"/>.</summary>
public sealed record GetEmployeeNamesQuery(IReadOnlyCollection<Guid> Ids) : IQuery<IReadOnlyList<EmployeeLookupItem>>;
