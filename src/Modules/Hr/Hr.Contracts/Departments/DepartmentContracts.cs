using BuildingBlocks.Messaging;

namespace Hr.Contracts.Departments;

public sealed record DepartmentSummary(
    Guid Id, string Code, string NameAr, Guid? ManagerId, string? ManagerName, bool IsActive);

/// <summary>One department of the Employees screen. <paramref name="EmployeeCount"/> - the people of the department the caller
/// may see, the same number <see cref="Employees.GetEmployeesQuery"/> counts for it; null for a department outside the
/// caller's scope.</summary>
public sealed record DepartmentLookupItem(
    Guid Id, string Code, string NameAr, Guid? ManagerId, string? ManagerName, bool IsActive, int? EmployeeCount);

public sealed record EmployeeRef(Guid Id, string Name, string EmployeeNumber);

public sealed record GetDepartmentsQuery(bool IncludeInactive) : IQuery<IReadOnlyList<DepartmentSummary>>;

public sealed record CreateDepartmentCommand(string Code, string NameAr) : ICommand<Guid>;

public sealed record UpdateDepartmentCommand(Guid Id, string Code, string NameAr) : ICommand;

/// <summary>FR-SCP-001: bumps both the previous and the new manager's security stamp in the same
/// call - either's <c>ManagedDepartmentIds</c> would otherwise be stale for up to the token's own
/// lifetime (H3's `exp = min(now+15min, validUntil)` bounds it, but this makes it immediate).</summary>
public sealed record AssignDepartmentManagerCommand(Guid Id, Guid? ManagerId) : ICommand;

public sealed record SetDepartmentActiveCommand(Guid Id, bool IsActive) : ICommand;

/// <summary>Gated on HR.Departments.AssignManager itself, not borrowed - a read-only name list for
/// the assign-manager screen's own picker.</summary>
public sealed record GetDepartmentManagerCandidatesQuery : IQuery<IReadOnlyList<EmployeeRef>>;

/// <summary>Gated on HR.Employees.View, not HR.Departments.View - the Employees screen's own
/// department filter/picker is not the same operation as opening the Departments management
/// screen (same reasoning H9's job-title/contract-type note already recorded). Active departments
/// only.</summary>
public sealed record GetDepartmentLookupQuery : IQuery<IReadOnlyList<DepartmentLookupItem>>;
