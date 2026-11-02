using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Identity.Events;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Domain.Identity;

/// <summary>
/// Both the HR employee record and the Identity login - Association's own decision D4, kept
/// exactly as it is there (CLAUDE.md's divergence table). <c>IdentityUser&lt;Guid&gt;</c> plus
/// every HR column that survives the out-of-scope trim: no <c>WorkScheduleId</c> (schedules),
/// no <c>BiometricId</c> (biometric devices), no <c>RequireAttendanceForLogin</c> (attendance -
/// its only purpose was gating attendance-based login, which does not exist here).
/// <para>
/// <b>Cannot derive <c>SharedKernel.Entity</c></b> - single inheritance already claims that slot
/// for <c>IdentityUser&lt;Guid&gt;</c>. Consequence: <c>DomainEventDispatcher&lt;TContext&gt;</c>
/// only drains events from the EF ChangeTracker's <c>Entries&lt;Entity&gt;()</c>, so an event
/// collected the way <c>Entity.AddDomainEvent</c> does would never be dispatched. Every mutator
/// below therefore returns the event(s) it caused (or <see langword="null"/>/empty for a no-op),
/// and the CALLING HANDLER enqueues them via the scoped <c>IDomainEventQueue</c> - the mechanism
/// <c>DomainEventDispatcher</c> already drains alongside the ChangeTracker, built for exactly
/// this "not a SharedKernel.Entity" case.
/// </para>
/// <para>
/// Implements <see cref="IAuditable"/> so employee changes land in <c>shared.audit_logs</c>
/// automatically, through the same interceptor every other auditable entity uses - no hand-kept
/// <c>CreatedAt</c>/<c>ModifiedAt</c> columns on this row; the audit trail is that history.
/// </para>
/// </summary>
internal sealed class Employee : IdentityUser<Guid>, IAuditable
{
    private Employee()
    {
    }

    /// <summary>
    /// FR-EMP-001. <c>UserName</c> is the local part of <paramref name="email"/> (before '@')
    /// when an email is given, falling back to <paramref name="employeeNumber"/> otherwise - so
    /// signing in with either the username or the email address converges on the same identity.
    /// See <see cref="ResolveUserName"/>.
    /// </summary>
    public static Result<Employee> Create(
        string employeeNumber,
        string firstNameAr,
        string lastNameAr,
        string nationalId,
        int jobTitleId,
        Guid departmentId,
        int contractTypeId,
        DateOnly hireDate,
        string? notes,
        string? email,
        string? phoneNumber,
        DateOnly? dateOfBirth = null,
        string? address = null,
        int userNameRetrySuffix = 0)
    {
        if (DomainErrors.Blank(employeeNumber))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(firstNameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (DomainErrors.Blank(lastNameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (DomainErrors.Blank(nationalId))
        {
            return DomainErrors.NumberRequired;
        }

        if (departmentId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        string resolvedUserName = ResolveUserName(email, employeeNumber, userNameRetrySuffix);
        return new Employee
        {
            EmployeeNumber = employeeNumber,
            UserName = resolvedUserName,
            NormalizedUserName = resolvedUserName.ToUpperInvariant(),
            FirstNameAr = firstNameAr,
            LastNameAr = lastNameAr,
            NationalId = nationalId,
            JobTitleId = jobTitleId,
            DepartmentId = departmentId,
            ContractTypeId = contractTypeId,
            HireDate = hireDate,
            DateOfBirth = dateOfBirth,
            EmploymentStatus = EmploymentStatus.Active,
            HasSystemAccess = false,
            MustChangePassword = true,
            // A1: UserManager.CreateAsync (AdminSeeder's own path) sets this from
            // Lockout.AllowedForNewUsers automatically; a row built directly via this factory and
            // db.Users.Add(...) never went through that, so it defaulted to false and
            // UserManager.IsLockedOutAsync returned false unconditionally however high
            // AccessFailedCount climbed - lockout never actually happened for anyone created
            // through CreateEmployeeHandler.
            LockoutEnabled = true,
            Notes = notes,
            Email = email,
            NormalizedEmail = email?.ToUpperInvariant(),
            PhoneNumber = phoneNumber,
            Address = address,
        };
    }

    /// <summary>FR-EMP-005's general-fields half - everything except <see cref="EmployeeNumber"/>
    /// and <see cref="NationalId"/>, which need <c>HR.Employees.UpdateIdentity</c> and go through
    /// <see cref="UpdateIdentity"/> instead.
    /// <para>
    /// D1 (FIX-1): <paramref name="regenerateUserName"/> replaces an internal
    /// <c>UserName == EmployeeNumber</c> re-check that used to run fresh on every call. That was a
    /// real, hand-verified bug across a retry loop that calls <see cref="Update"/> more than once
    /// on the SAME tracked entity (<c>UpdateEmployeeHandler</c>'s username-collision retry): attempt
    /// 1's (uncommitted, but still in-memory) mutation already overwrote <see cref="UserName"/>
    /// with the colliding candidate, so attempt 2's re-check saw <c>UserName != EmployeeNumber</c>
    /// and silently skipped regeneration - resubmitting the IDENTICAL candidate on every remaining
    /// attempt instead of a new suffixed one, until the loop exhausted its attempts and returned a
    /// false <c>Employee.UserNameGenerationFailed</c> even though a free candidate existed. The
    /// caller now decides once, from the entity's state before the retry loop's first mutation, and
    /// that decision is threaded through unchanged on every attempt.
    /// </para>
    /// </summary>
    public Result Update(
        string firstNameAr,
        string lastNameAr,
        int jobTitleId,
        Guid departmentId,
        int contractTypeId,
        DateOnly hireDate,
        string? notes,
        string? email,
        string? phoneNumber,
        DateOnly? dateOfBirth,
        string? address,
        bool regenerateUserName,
        int userNameRetrySuffix = 0)
    {
        if (DomainErrors.Blank(firstNameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (DomainErrors.Blank(lastNameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (departmentId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        FirstNameAr = firstNameAr;
        LastNameAr = lastNameAr;
        JobTitleId = jobTitleId;
        DepartmentId = departmentId;
        ContractTypeId = contractTypeId;
        HireDate = hireDate;
        Notes = notes;
        Email = email;
        NormalizedEmail = email?.ToUpperInvariant();
        PhoneNumber = phoneNumber;

        // Only re-derive UserName when the caller determined it was still the employee-number
        // fallback (never a chosen login name) before this retry loop's first attempt -
        // recomputing unconditionally would let an edit to an unrelated field silently rename
        // someone else's login on a suffix collision (see class doc for why this can no longer be
        // re-derived from current, possibly-already-mutated state).
        if (regenerateUserName)
        {
            string resolvedUserName = ResolveUserName(email, EmployeeNumber, userNameRetrySuffix);
            UserName = resolvedUserName;
            NormalizedUserName = resolvedUserName.ToUpperInvariant();
        }

        DateOfBirth = dateOfBirth;
        Address = address;

        return Result.Success();
    }

    /// <summary>FR-EMP-005: Employee Number and National ID changes require
    /// <c>HR.Employees.Update</c> <b>and</b> <c>HR.Employees.UpdateIdentity</c> - enforced by the
    /// handler requiring both, not here. Also recomputes <see cref="DateOfBirth"/> from the new
    /// <paramref name="nationalId"/>, but only when the current value was itself derived from the
    /// OLD id (or is absent) - a hand-typed value survives an unrelated identity edit.
    /// <para>
    /// D1 (FIX-1): <paramref name="regenerateUserName"/> replaces an internal
    /// <c>UserName == EmployeeNumber</c> re-check for the identical reason <see cref="Update"/>'s
    /// own class doc records - <c>UpdateEmployeeIdentityHandler</c>'s own username-collision retry
    /// loop calls this method more than once on the same tracked entity, and this method ALSO
    /// reassigns <see cref="EmployeeNumber"/> itself on every call (the very field the old internal
    /// check compared <see cref="UserName"/> against), so a fresh per-call re-check was doubly
    /// wrong here: both sides of the comparison could already be attempt 1's mutated values by
    /// attempt 2.</para>
    /// </summary>
    public Result UpdateIdentity(string employeeNumber, string nationalId, DateOnly today, bool regenerateUserName, int userNameRetrySuffix = 0)
    {
        bool wasDerived = DateOfBirth is null
            || EgyptianNationalId.TryParse(NationalId, today, out NationalIdInfo old) && DateOfBirth == old.DateOfBirth;

        // DR: both checks before any change - a refusal leaves the entity as it was.
        if (DomainErrors.Blank(employeeNumber) || DomainErrors.Blank(nationalId))
        {
            return DomainErrors.NumberRequired;
        }

        EmployeeNumber = employeeNumber;

        if (regenerateUserName)
        {
            string resolvedUserName = ResolveUserName(Email, employeeNumber, userNameRetrySuffix);
            UserName = resolvedUserName;
            NormalizedUserName = resolvedUserName.ToUpperInvariant();
        }

        NationalId = nationalId;

        if (wasDerived && EgyptianNationalId.TryParse(nationalId, today, out NationalIdInfo parsed))
        {
            DateOfBirth = parsed.DateOfBirth;
        }

        return Result.Success();
    }

    /// <summary>The local part of <paramref name="email"/> (before '@'), or
    /// <paramref name="employeeNumber"/> when there is none, with a numeric suffix appended
    /// starting at 2 when <paramref name="retrySuffix"/> is positive - the collision-retry
    /// mechanism a create/update handler drives on a username uniqueness violation.</summary>
    private static string ResolveUserName(string? email, string employeeNumber, int retrySuffix)
    {
        string baseName = DeriveUserName(email, employeeNumber);
        return retrySuffix > 0 ? $"{baseName}{retrySuffix + 1}" : baseName;
    }

    private static string DeriveUserName(string? email, string employeeNumber)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return employeeNumber;
        }

        int at = email.IndexOf('@');
        string local = at > 0 ? email[..at] : email;
        return string.IsNullOrWhiteSpace(local) ? employeeNumber : local;
    }

    public string EmployeeNumber { get; private set; } = null!;
    public string FirstNameAr { get; private set; } = null!;
    public string LastNameAr { get; private set; } = null!;
    public string NationalId { get; private set; } = null!;
    public int JobTitleId { get; private set; }
    public Guid DepartmentId { get; private set; }
    public int ContractTypeId { get; private set; }
    public DateOnly HireDate { get; private set; }
    public DateOnly? TerminationDate { get; private set; }

    /// <summary>Auto-filled from <see cref="NationalId"/> when it parses as a structurally valid
    /// Egyptian national id, but always editable and never overwritten by a failed parse.</summary>
    public DateOnly? DateOfBirth { get; private set; }

    public EmploymentStatus EmploymentStatus { get; private set; }

    public bool HasSystemAccess { get; private set; }
    public bool MustChangePassword { get; private set; }
    public DateTimeOffset? LastLoginAt { get; private set; }
    public DateTimeOffset? PasswordChangedAt { get; private set; }

    /// <summary>Composed from the required Arabic parts - Arabic names are data, not translatable
    /// UI text, so this is not a resource lookup.</summary>
    public string DisplayName => $"{FirstNameAr} {LastNameAr}";

    public string? Notes { get; private set; }
    public string? Address { get; private set; }

    /// <summary>H13: points at the current live <c>EmployeeFile</c> row of
    /// <c>FilePurpose.ProfileImage</c>, or <see langword="null"/> when none is set. Bare
    /// <c>Guid?</c>, no navigation - matches <see cref="Department.ManagerId"/>'s own established
    /// choice (H1) for a same-schema reference nothing needs to eagerly load.</summary>
    public Guid? ProfileImageFileId { get; private set; }

    public Department Department { get; private set; } = null!;
    public JobTitle JobTitle { get; private set; } = null!;
    public ContractType ContractType { get; private set; } = null!;

    /// <summary>
    /// FR-EMP-006: legal transitions are Active&lt;-&gt;Inactive, Active&lt;-&gt;Suspended, any-&gt;Terminated.
    /// Terminated is final - no transition out of it, including to itself, is a no-op; it is
    /// rejected like any other illegal transition. A call with the employee's current
    /// (non-Terminated) status IS a genuine no-op: no event, no state change.
    /// </summary>
    /// <returns>
    /// The event(s) this transition caused, for the caller to enqueue via
    /// <c>IDomainEventQueue</c> - empty for the idempotent no-op case. A rejected transition is
    /// an expected business failure (FR-EMP-006), never a thrown exception - CLAUDE.md's rule:
    /// handlers return <c>Result</c>, expected failures are never thrown. A genuine
    /// <see cref="ArgumentNullException"/> for a missing <paramref name="terminationDate"/> when
    /// <paramref name="newStatus"/> IS legal remains a thrown exception - that is a caller
    /// programming error (the handler's own validator should have caught it before this ever
    /// runs), not a fact about the employee's state.
    /// </returns>
    public Result<IReadOnlyList<IDomainEvent>> ChangeStatus(
        EmploymentStatus newStatus, DateTimeOffset now, DateOnly? terminationDate = null)
    {
        if (EmploymentStatus == EmploymentStatus.Terminated)
        {
            return Result.Failure<IReadOnlyList<IDomainEvent>>(EmployeeErrors.AlreadyTerminated);
        }

        if (newStatus == EmploymentStatus)
        {
            return Result.Success<IReadOnlyList<IDomainEvent>>([]);
        }

        bool isLegal = newStatus == EmploymentStatus.Terminated
            || newStatus == EmploymentStatus.Active
                && EmploymentStatus is EmploymentStatus.Inactive or EmploymentStatus.Suspended
            || newStatus is EmploymentStatus.Inactive or EmploymentStatus.Suspended
                && EmploymentStatus == EmploymentStatus.Active;

        if (!isLegal)
        {
            return Result.Failure<IReadOnlyList<IDomainEvent>>(
                EmployeeErrors.IllegalStatusTransition(EmploymentStatus, newStatus));
        }

        if (newStatus == EmploymentStatus.Terminated)
        {
            if (terminationDate is null)
            {
                return Result.Failure<IReadOnlyList<IDomainEvent>>(EmployeeErrors.TerminationDateRequired);
            }

            TerminationDate = terminationDate;
        }

        EmploymentStatus oldStatus = EmploymentStatus;
        EmploymentStatus = newStatus;

        var events = new List<IDomainEvent> { new EmployeeStatusChanged(Id, oldStatus, newStatus, now) };

        // FR-EMP-007: any transition away from Active sets HasSystemAccess false. Returning to
        // Active does NOT restore it - an authorized user must call GrantAccess explicitly.
        if (newStatus != EmploymentStatus.Active && HasSystemAccess)
        {
            HasSystemAccess = false;
            events.Add(new EmployeeAccessRevoked(Id, now));
        }

        return Result.Success<IReadOnlyList<IDomainEvent>>(events);
    }

    /// <summary>FR-ACT-001. Idempotent - granting to an employee who already has access returns
    /// <see langword="null"/>. A4: also stamps <see cref="PasswordChangedAt"/> at the moment the
    /// initial password is set - the caller (<c>GrantEmployeeAccessHandler</c>) calls this only
    /// after the password write has already succeeded, so "now" genuinely is when the password
    /// changed, not an approximation. Without this, a brand-new login's password age is measured
    /// from a null baseline forever (FR-LOG's max-age check treats null as "nothing to expire
    /// against yet") - harmless on its own, but the same gap <see cref="MarkPasswordReset"/> had
    /// for an admin reset.</summary>
    public EmployeeAccessGranted? GrantAccess(DateTimeOffset now)
    {
        if (HasSystemAccess)
        {
            return null;
        }

        HasSystemAccess = true;
        MustChangePassword = true;
        PasswordChangedAt = now;
        return new EmployeeAccessGranted(Id, now);
    }

    /// <summary>FR-ACT-002. Idempotent - revoking an employee who already has none returns
    /// <see langword="null"/>. Stamp-invalidating: live sessions must be invalidated within 60 s.</summary>
    public EmployeeAccessRevoked? RevokeAccess(DateTimeOffset now)
    {
        if (!HasSystemAccess)
        {
            return null;
        }

        HasSystemAccess = false;
        return new EmployeeAccessRevoked(Id, now);
    }

    /// <summary>FR-ACT-006: an admin reset forces the next sign-in to change the password. The
    /// new hash itself is written by <c>UserManager&lt;Employee&gt;</c>, not here - this flips the
    /// HR-specific column Identity does not know about. A4: also stamps
    /// <see cref="PasswordChangedAt"/> - without it, the password-age check (FR-ACT-005) still
    /// saw the OLD timestamp against the brand-new password and could return
    /// <c>Auth.PasswordExpired</c> for a password that had never been used, with no way back
    /// short of a second admin reset (<c>/change-password</c> itself requires authentication).
    /// Same method now serves <c>Login</c>'s natural-expiry branch (W3): rather than refusing an
    /// expired sign-in outright, it marks the password for a forced change and lets the sign-in
    /// through with a token A2's per-request hook then restricts to
    /// <c>/api/auth/change-password</c> - a naturally expired password is recoverable the same
    /// way an admin-issued temporary one is, instead of bricking the account.</summary>
    public void MarkPasswordReset(DateTimeOffset now)
    {
        MustChangePassword = true;
        PasswordChangedAt = now;
    }

    /// <summary>FR-LOG-001/008 success path: stamps the login time. Does not touch
    /// <see cref="PasswordChangedAt"/> or <see cref="MustChangePassword"/> - those change only
    /// through an actual password change.</summary>
    public void RecordSuccessfulLogin(DateTimeOffset now) => LastLoginAt = now;

    /// <summary>FR-ACT-005/006: called after the new password hash and security stamp are
    /// already written (through <c>UserManager.ChangePasswordAsync</c>) - this covers the two
    /// HR-specific columns Identity does not know about.</summary>
    public void CompletePasswordChange(DateTimeOffset now)
    {
        MustChangePassword = false;
        PasswordChangedAt = now;
    }

    /// <summary>H13: repoints the current profile image, or clears it with <see langword="null"/>.
    /// Never removes the previous <c>EmployeeFile</c> row itself - the caller does that separately
    /// (BR-007, matches the source's own <c>UploadProfileImageAsync</c>/<c>RemoveProfileImageAsync</c>,
    /// neither of which soft-deletes a superseded row, only the one being explicitly removed).</summary>
    public void SetProfileImage(Guid? fileId) => ProfileImageFileId = fileId;
}
