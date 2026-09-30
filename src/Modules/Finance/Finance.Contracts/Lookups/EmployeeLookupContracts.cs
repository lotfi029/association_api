using BuildingBlocks.Messaging;

namespace Finance.Contracts.Lookups;

/// <summary>
/// WA (web chain, G-A1). Finance's own locally-declared employee-lookup shape - deliberately NOT shared with the
/// identically-shaped Inventory/Kitchen <c>EmployeeLookupItem</c>s (no <c>*.Contracts</c> project references another
/// module's). <c>Finance.Application</c> maps <c>Hr.Contracts.EmployeeDirectoryRef</c> into it.
/// </summary>
public sealed record EmployeeLookupItem(Guid Id, string EmployeeNumber, string FullNameAr, bool IsActive);

/// <summary>
/// WA (G-A1): the employee picker of the fund access list (<c>PUT /funds/{id}/access</c> takes employee ids) and of an
/// account's custodian - a FinanceManager holds neither <c>HR.Employees.View</c> nor a Kitchen/Inventory lookup
/// permission. <paramref name="Ids"/> resolves exactly those, active AND inactive (an existing access row or custodian
/// still shows its name), at most 200; otherwise <paramref name="Search"/> (name or employee number) returns active
/// employees only, <paramref name="Take"/> clamped to [1, 50] (default 20).
/// </summary>
public sealed record GetFinanceEmployeeLookupQuery(string? Search, IReadOnlyList<Guid>? Ids, int Take) : IQuery<IReadOnlyList<EmployeeLookupItem>>;
