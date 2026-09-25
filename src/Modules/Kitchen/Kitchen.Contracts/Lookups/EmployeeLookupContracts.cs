using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Lookups;

/// <summary>
/// B1. Kitchen's own locally-declared employee-lookup shape - deliberately NOT shared with
/// Inventory's identically-shaped <c>Inventory.Contracts.Lookups.EmployeeLookupItem</c>, matching
/// this codebase's standing rule that no <c>*.Contracts</c> project references another module's
/// <c>*.Contracts</c> project. Kitchen's own <c>*.Application</c> handler maps
/// <c>Hr.Contracts.EmployeeDirectoryRef</c> into this type.
/// </summary>
public sealed record EmployeeLookupItem(Guid Id, string EmployeeNumber, string FullNameAr, bool IsActive);

/// <summary>Kitchen.Kitchens.AssignStaff - the assign-staff screen's own candidate picker.
/// <paramref name="Take"/> is clamped to [1, 50] (default 20 when &lt;= 0), never rejected.</summary>
public sealed record GetKitchenStaffCandidatesQuery(string? Search, int Take) : IQuery<IReadOnlyList<EmployeeLookupItem>>;

/// <summary>Kitchen.Kitchens.View - resolves the actor of a Kitchen document by id. No
/// <see cref="EmployeeLookupItem.IsActive"/> filter (a former employee's name must still resolve on
/// an old document); capped at 200 ids by <see cref="GetKitchenEmployeeNamesValidator"/>.</summary>
public sealed record GetKitchenEmployeeNamesQuery(IReadOnlyCollection<Guid> Ids) : IQuery<IReadOnlyList<EmployeeLookupItem>>;
