using BuildingBlocks.Messaging;

namespace Hr.Contracts.Employees;

public sealed record EmployeeListItem(
    Guid Id,
    string EmployeeNumber,
    string FullNameAr,
    string? FullNameEn,
    string DepartmentNameAr,
    string JobTitleNameAr,
    string EmploymentStatus,
    bool HasSystemAccess);

public sealed record EmployeeListPage(IReadOnlyList<EmployeeListItem> Items, int TotalCount);

/// <param name="ProfileImageFileId">FIX-3 (post-review F2). <c>GetEmployeeFilesQuery</c> can
/// return several active <c>ProfileImage</c> rows - <c>UploadProfileImage</c>'s own doc comment
/// deliberately leaves a superseded row's <c>IsActive</c> untouched so upload history stays
/// visible - so nothing in that list tells a client which one is live. This is that pointer: the
/// same <c>Employee.ProfileImageFileId</c> the domain already uses as its own source of truth,
/// made reachable here instead of only in the database.</param>
public sealed record EmployeeDetail(
    Guid Id,
    string EmployeeNumber,
    string FirstNameAr,
    string LastNameAr,
    string? FirstNameEn,
    string? LastNameEn,
    string NationalId,
    string? Email,
    string? PhoneNumber,
    int JobTitleId,
    string JobTitleNameAr,
    Guid DepartmentId,
    string DepartmentNameAr,
    int ContractTypeId,
    string ContractTypeNameAr,
    DateOnly HireDate,
    DateOnly? DateOfBirth,
    DateOnly? TerminationDate,
    string EmploymentStatus,
    bool HasSystemAccess,
    bool MustChangePassword,
    string? Notes,
    DateTimeOffset? LockoutEnd,
    string? Address,
    Guid? ProfileImageFileId);

/// <summary>The self-service shape <c>GetMyProfileQuery</c> returns - deliberately smaller and
/// differently shaped than <see cref="EmployeeDetail"/> (no NationalId, no RowVersion-equivalent,
/// no access/lockout fields), matching the source's own distinct <c>MyProfile</c> DTO rather than
/// reusing the admin detail shape.</summary>
/// <param name="ProfileImageFileId">FIX-4 (post-FIX-3 review G1). Same pointer F2 added to
/// <see cref="EmployeeDetail"/>, and for the same reason - <c>GetEmployeeFilesQuery</c> can return
/// several active <c>ProfileImage</c> rows with no discriminator of its own. F2's fix did not
/// reach a scope-limited manager (or a plain Employee, who holds no <c>HR.Employees.View</c> by
/// default - see <c>RoleClaimSeeder</c>) viewing their own record: <c>GetEmployeeHandler</c>
/// chains <c>ApplyScope</c> directly, whose department branch excludes the caller's own row by
/// construction, and <c>GetMyProfile</c> is that caller's only route to see this at all.</param>
public sealed record MyProfile(
    string DisplayName,
    string EmployeeNumber,
    string? Email,
    string? PhoneNumber,
    string DepartmentName,
    string JobTitleName,
    string ContractTypeName,
    DateOnly HireDate,
    string EmploymentStatus,
    DateOnly? DateOfBirth,
    Guid? ProfileImageFileId);

/// <summary>FR-EMP-009's filters. <c>Page</c> is zero-based, matching the source.</summary>
public sealed record GetEmployeesQuery(
    string? SearchText,
    Guid? DepartmentId,
    int? JobTitleId,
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
    string? FirstNameEn,
    string? LastNameEn,
    string NationalId,
    int JobTitleId,
    Guid DepartmentId,
    int ContractTypeId,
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
    string? FirstNameEn,
    string? LastNameEn,
    int JobTitleId,
    Guid DepartmentId,
    int ContractTypeId,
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

/// <summary>FR-ACT-006: the admin supplies the new password directly - no generated-password
/// variant exists for reset in the source (only Grant has one).</summary>
public sealed record ResetEmployeePasswordCommand(Guid EmployeeId, string NewPassword) : ICommand;

/// <summary>FR-ACT-007: clears only Identity's own <c>LockoutEnd</c> - matches the source's
/// literal single-property-assignment mechanism, not a token-based unlock flow.</summary>
public sealed record UnlockEmployeeCommand(Guid EmployeeId) : ICommand;

/// <summary>H13. <c>Content</c> is already fully read into memory by the endpoint's own bounded,
/// chunked copy before this command is built - the command itself carries plain bytes, matching
/// every other command in this module (no <c>IFormFile</c>/stream ever crosses into
/// <c>Hr.Application</c>). Returns the new <c>EmployeeFile</c> id.</summary>
public sealed record UploadProfileImageCommand(Guid EmployeeId, byte[] Content, string OriginalFileName) : ICommand<Guid>;

public sealed record RemoveProfileImageCommand(Guid EmployeeId) : ICommand;

/// <summary>FR-EMP-003: previous versions are retained, never overwritten - this always inserts a
/// new row (matches the source's real <c>UploadContractAsync</c>, confirmed by H13's research
/// pass). Returns the new <c>EmployeeFile</c> id.</summary>
public sealed record UploadContractCommand(Guid EmployeeId, byte[] Content, string OriginalFileName) : ICommand<Guid>;

/// <summary>Removes only the current contract - the highest-versioned live row for this employee
/// (matches the source's own <c>RemoveContractAsync</c>: earlier, already-superseded versions are
/// untouched, they were never "current" to begin with).</summary>
public sealed record RemoveContractCommand(Guid EmployeeId) : ICommand;

/// <summary>H13, not in the plan's own placeholder count - added for the same reason H4 kept
/// <c>GetEmployeeRolesAsync</c> beyond its placeholder count: without a query, uploads have no
/// contract-respecting way to be verified or displayed. Matches the source's real
/// <c>GetEmployeeFilesQuery</c>, gated the same as the employee record itself
/// (<c>HR.Employees.View</c>), not a separate atomic permission.</summary>
public sealed record EmployeeFileItem(
    Guid Id, string Purpose, string OriginalName, string ContentType, long SizeBytes, int Version, DateTime UploadedAtUtc, Guid UploadedBy);

public sealed record GetEmployeeFilesQuery(Guid EmployeeId) : IQuery<IReadOnlyList<EmployeeFileItem>>;

/// <summary>D2 (FIX-1). <c>RelativePath</c> is resolved against the configured storage root by the
/// endpoint's own <c>FileStorage</c> instance - <c>Hr.Infrastructure</c>-internal, never exposed to
/// the client directly; the response is the streamed file itself, not this record.</summary>
public sealed record EmployeeFileDownload(string RelativePath, string ContentType, string OriginalName);

/// <summary>Scoped identically to <see cref="GetEmployeeFilesQuery"/> (<c>HR.Employees.View</c>) -
/// a direct-by-id download is exactly the same previously-shipped-IDOR class H13 already closed for
/// the list read (H13's research pass: the source's own <c>ListFilesAsync</c> originally took an
/// employee id with no scope check at all).</summary>
public sealed record GetEmployeeFileDownloadQuery(Guid EmployeeId, Guid FileId) : IQuery<EmployeeFileDownload>;
