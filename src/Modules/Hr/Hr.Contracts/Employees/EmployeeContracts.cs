using BuildingBlocks.Messaging;

namespace Hr.Contracts.Employees;

/// <summary><paramref name="RoleNamesAr"/> - the Arabic names of the roles the person holds, in name order; empty when they
/// hold none, null when the caller may not read a person's roles (neither <c>HR.Employees.AssignRoles</c> nor
/// <c>Identity.Roles.View</c>).</summary>
public sealed record EmployeeListItem(
    Guid Id,
    string EmployeeNumber,
    string FullNameAr,
    string DepartmentNameAr,
    string EmploymentStatus,
    bool HasSystemAccess,
    IReadOnlyList<string>? RoleNamesAr);

public sealed record EmployeeListPage(IReadOnlyList<EmployeeListItem> Items, int TotalCount);

/// <param name="MayManage">False when the person holds a permission the reader lacks: the API then refuses the reader's
/// changes to their sign-in and roles (403 <c>Employee.CannotManageMorePrivileged</c>), so the screen hides the buttons and
/// says why. True is not a permission: each change still needs its own, and nobody changes their own roles.</param>
/// <param name="CanHoldRoles">False before sign-in was ever granted: the API then refuses to give the person a role
/// (<c>Employee.AccessNotGranted</c>). It stays true after the sign-in is turned off.</param>
public sealed record EmployeeDetail(
    Guid Id,
    string EmployeeNumber,
    string FirstNameAr,
    string LastNameAr,
    string NationalId,
    string? Email,
    string? PhoneNumber,
    Guid DepartmentId,
    string DepartmentNameAr,
    DateOnly HireDate,
    DateOnly? DateOfBirth,
    DateOnly? TerminationDate,
    string EmploymentStatus,
    bool HasSystemAccess,
    bool MustChangePassword,
    string? Notes,
    DateTimeOffset? LockoutEnd,
    string? Address,
    bool MayManage,
    bool CanHoldRoles);

/// <summary>The self-service shape <c>GetMyProfileQuery</c> returns - deliberately smaller and
/// differently shaped than <see cref="EmployeeDetail"/> (no NationalId, no RowVersion-equivalent,
/// no access/lockout fields), matching the source's own distinct <c>MyProfile</c> DTO rather than
/// reusing the admin detail shape.</summary>
public sealed record MyProfile(
    string DisplayName,
    string EmployeeNumber,
    string? Email,
    string? PhoneNumber,
    string DepartmentName,
    DateOnly HireDate,
    string EmploymentStatus,
    DateOnly? DateOfBirth);

/// <summary>FR-EMP-009's filters. <c>Page</c> is zero-based, matching the source.</summary>
public sealed record GetEmployeesQuery(
    string? SearchText,
    Guid? DepartmentId,
    string? Status,
    bool? HasSystemAccess,
    Guid? RoleId,
    int Page,
    int PageSize) : IQuery<EmployeeListPage>;

public sealed record GetEmployeeQuery(Guid Id) : IQuery<EmployeeDetail>;

public sealed record GetMyProfileQuery : IQuery<MyProfile>;

/// <summary>No <c>EmployeeNumber</c> field - the source's own UI no longer offers a manual one
/// (a 2026-09-08 owner request, per the handler's own doc comment); server-side generation
/// (<c>EMP_####</c>) is the only path in this port, matching the source's actual current
/// behavior rather than its still-nullable-but-dead command field. No WorkScheduleId/BiometricId/
/// RequireAttendanceForLogin - out of scope (schedules/attendance, B1).</summary>
public sealed record CreateEmployeeCommand(
    string FirstNameAr,
    string LastNameAr,
    string NationalId,
    Guid DepartmentId,
    DateOnly HireDate,
    string? Notes,
    string? Email,
    string? PhoneNumber,
    DateOnly? DateOfBirth,
    string? Address) : ICommand<Guid>;

/// <summary>FR-EMP-005's general-fields half - everything except EmployeeNumber/NationalId, which
/// go through <see cref="UpdateEmployeeIdentityCommand"/>. No RowVersion - this port has no
/// optimistic-concurrency column anywhere (H10's own already-recorded decision).</summary>
public sealed record UpdateEmployeeCommand(
    Guid Id,
    string FirstNameAr,
    string LastNameAr,
    Guid DepartmentId,
    DateOnly HireDate,
    string? Notes,
    string? Email,
    string? PhoneNumber,
    DateOnly? DateOfBirth,
    string? Address) : ICommand;

/// <summary>FR-EMP-005: requires BOTH HR.Employees.Update and HR.Employees.UpdateIdentity -
/// enforced by the endpoint stacking both gates, matching the source's own stacked
/// <c>[RequiresPermission]</c> attributes.</summary>
public sealed record UpdateEmployeeIdentityCommand(Guid Id, string EmployeeNumber, string NationalId) : ICommand;

/// <summary>FR-EMP-006/007. No RowVersion - this port has no optimistic-concurrency column
/// anywhere (H10's own decision).</summary>
public sealed record ChangeEmployeeStatusCommand(Guid Id, string NewStatus, DateOnly? TerminationDate) : ICommand;

/// <summary>FR-ACT-001. Never assigns a role - that is entirely the separate Roles feature's job
/// (H4's <c>AssignRoleCommand</c>), matching the source's own split exactly (confirmed by its
/// absence from the source's `GrantAccessCoreAsync`, not assumed).</summary>
public sealed record GrantEmployeeAccessCommand(Guid EmployeeId, string InitialPassword) : ICommand;

/// <summary>The generated-password variant - the one the source's own current UI actually uses.
/// Returns the plaintext once, on success only; a failure anywhere discards it.</summary>
public sealed record GrantEmployeeAccessWithGeneratedPasswordCommand(Guid EmployeeId) : ICommand<string>;

public sealed record RevokeEmployeeAccessCommand(Guid EmployeeId) : ICommand;

/// <summary>FR-ACT-006: the admin supplies the new password directly.</summary>
public sealed record ResetEmployeePasswordCommand(Guid EmployeeId, string NewPassword) : ICommand;

/// <summary>association_docs#178: the same reset with a password the system chooses. Returns the plaintext once, on success
/// only; it is never stored or logged.</summary>
public sealed record ResetEmployeePasswordWithGeneratedPasswordCommand(Guid EmployeeId) : ICommand<string>;

/// <summary>FR-ACT-007: clears only Identity's own <c>LockoutEnd</c> - matches the source's
/// literal single-property-assignment mechanism, not a token-based unlock flow.</summary>
public sealed record UnlockEmployeeCommand(Guid EmployeeId) : ICommand;
