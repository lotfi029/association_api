namespace Hr.Contracts;

/// <summary>
/// B1. A read-only, cross-module directory of employees - the same "one thing / many things" batch
/// shape every other module's own directory interface already uses
/// (<c>Inventory.Contracts.IProductDirectory</c>, <c>Beneficiaries.Contracts.IBeneficiaryDirectory</c>),
/// added to Hr here because no module outside Hr could resolve an employee's name at all:
/// <c>WarehouseKeeperItem</c>/<c>KitchenStaffItem</c> carried only a bare <c>EmployeeId</c>, and a
/// document's own actor fields (<c>ReceivedByEmployeeId</c>, <c>IssuedByEmployeeId</c>, ...) are ids
/// too.
/// <para>
/// Named <see cref="IEmployeeDirectory"/>/<see cref="EmployeeDirectoryRef"/>, deliberately NOT
/// <c>EmployeeRef</c> - <c>Hr.Contracts.Departments.EmployeeRef(Guid Id, string Name, string
/// EmployeeNumber)</c> already exists with a different shape (no <see cref="EmployeeDirectoryRef.IsActive"/>,
/// and <c>Name</c> is a single already-joined string) for the department-manager picker. Reusing
/// that name for a differently-shaped type would recreate the exact same-name/different-shape
/// confusion this codebase avoids everywhere else.
/// </para>
/// <para>
/// Implemented as <c>EmployeeDirectory</c> in <c>Hr.Infrastructure</c>. Consumers (Inventory,
/// Kitchen) reference this interface only from their own <c>*.Application</c> project - never from
/// their own <c>*.Contracts</c> project, matching this codebase's standing invariant that no
/// <c>*.Contracts</c> project references another module's <c>*.Contracts</c> project - and map
/// <see cref="EmployeeDirectoryRef"/> into their own locally-declared <c>EmployeeLookupItem</c> (one
/// per consumer, deliberately duplicated rather than shared, matching
/// <c>WarehouseKeeperItem</c>/<c>KitchenStaffItem</c>'s own never-shared-DTO precedent).
/// </para>
/// </summary>
public interface IEmployeeDirectory
{
    /// <summary>Batch-resolves ids to names, with NO <see cref="EmployeeDirectoryRef.IsActive"/>
    /// filter - this also resolves the actor of an old document (a receipt's
    /// <c>ReceivedByEmployeeId</c>, ...) whose employee may since have left, and a name that
    /// silently disappears from a historical record is worse than one that still shows for a
    /// former employee.</summary>
    Task<IReadOnlyList<EmployeeDirectoryRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>
    /// Free-text search (matches <see cref="EmployeeDirectoryRef.FullNameAr"/> or
    /// <see cref="EmployeeDirectoryRef.EmployeeNumber"/>) for a candidate picker - a warehouse
    /// keeper or kitchen staff assignment screen. <paramref name="activeOnly"/> is the only place
    /// this method filters on <see cref="EmployeeDirectoryRef.IsActive"/> - a picker should never
    /// offer a former employee as a new assignment candidate.
    /// </summary>
    Task<IReadOnlyList<EmployeeDirectoryRef>> SearchAsync(string? search, int take, bool activeOnly, CancellationToken ct = default);

    /// <summary>KS-A1 (S11): number, Arabic name, job title and department for the kitchen staff
    /// dashboard - org-wide like <see cref="GetAsync"/>, active and inactive alike.</summary>
    Task<IReadOnlyList<EmployeeProfileRef>> GetProfilesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>FIX-1 (A6): the ids of every employee (active or not) whose department is one of
    /// <paramref name="departmentIds"/> - for a department-scoped caller's view of another module's staff (the kitchen
    /// staff dashboard). Org-wide read like the other members; the caller narrows by its own departments.</summary>
    Task<IReadOnlyList<Guid>> GetIdsInDepartmentsAsync(IReadOnlyCollection<Guid> departmentIds, CancellationToken ct = default);

    /// <summary>Finance rev. 2 L7 (payroll sheet): every department (only the active ones with
    /// <paramref name="activeOnly"/>) with its headcount = employees whose <c>EmploymentStatus</c> is Active. Counts only -
    /// never an employee id or name (SR-8.5). Org-wide like the other members.</summary>
    Task<IReadOnlyList<DepartmentHeadcountRef>> GetDepartmentHeadcountsAsync(bool activeOnly, CancellationToken ct = default);
}

public sealed record DepartmentHeadcountRef(Guid Id, string Code, string NameAr, bool IsActive, int Headcount);

public sealed record EmployeeProfileRef(Guid Id, string EmployeeNumber, string FullNameAr, string? JobTitleAr, string? DepartmentAr, bool IsActive);

public sealed record EmployeeDirectoryRef(Guid Id, string EmployeeNumber, string FullNameAr, bool IsActive);
