using SharedKernel;

namespace Hr.Domain.Errors;

internal static class EmployeeErrors
{
    public static readonly Error NotFound = Error.NotFound("Employee.NotFound", "Employee was not found.");

    /// <summary>FR-EMP-006: Terminated is final - no transition out of it, including to itself,
    /// is a no-op.</summary>
    public static readonly Error AlreadyTerminated =
        Error.Conflict("Employee.AlreadyTerminated", "This employee is Terminated; no further status transition is permitted.");

    public static Error IllegalStatusTransition(Enums.EmploymentStatus from, Enums.EmploymentStatus to) =>
        Error.Conflict("Employee.IllegalStatusTransition", $"{from} -> {to} is not a legal transition.");

    public static readonly Error TerminationDateRequired = Error.BadRequest(
        "Employee.TerminationDateRequired", "A termination date is required when status becomes Terminated.");

    /// <summary>SEC-2/R1: not a G5 (self-modification) check - self-revoke is not an escalation,
    /// it is a self-lockout. Nothing else stops an admin revoking their own access once
    /// <c>ScopeGuard</c> stops excluding self by construction (R1); G1 alone (last enabled holder
    /// of <c>Identity.Roles.AssignPermissions</c>) does not catch every case, since an admin with
    /// a co-holder could still lock themselves out of everything else.</summary>
    public static readonly Error CannotRevokeOwnAccess =
        Error.Forbidden("Employee.CannotRevokeOwnAccess", "You cannot revoke your own system access.");

    /// <summary>SEC-2/R1: the identical self-lockout risk as <see cref="CannotRevokeOwnAccess"/>,
    /// by a second route - a transition away from Active also clears <c>HasSystemAccess</c>
    /// (<c>Employee.ChangeStatus</c>), so this needs the same guard for the same reason.</summary>
    public static readonly Error CannotChangeOwnStatus =
        Error.Forbidden("Employee.CannotChangeOwnStatus", "You cannot change your own employment status.");

    public static readonly Error NationalIdInvalidFormat = Error.BadRequest(
        "Employee.NationalIdInvalidFormat", "National ID is not a structurally valid 14-digit Egyptian national ID.");

    public static readonly Error NationalIdTaken =
        Error.Conflict("Employee.NationalIdTaken", "This national ID is already in use by another employee.");

    /// <summary>RV6 (HR-M5): one employee per email - a duplicate made login-by-email fail (500) for both.</summary>
    public static readonly Error EmailTaken = Error.Conflict("Employee.EmailTaken", "This email address is already used by another employee.");

    public static readonly Error EmployeeNumberTaken =
        Error.Conflict("Employee.EmployeeNumberTaken", "This employee number is already in use.");

    public static readonly Error UserNameGenerationFailed = Error.Conflict(
        "Employee.UserNameGenerationFailed", "Could not generate a unique username after several attempts.");

    public static readonly Error LastAssignPermissionsHolder = Error.Forbidden(
        "Employee.LastAssignPermissionsHolder",
        "This would leave no enabled employee holding Identity.Roles.AssignPermissions.");

    public static readonly Error EmailRequiredForAccess = Error.BadRequest(
        "Employee.EmailRequiredForAccess", "An email address is required before granting system access.");

    /// <summary>B1.1-1: assigning a role to an employee whose <c>SecurityStamp</c> is still null
    /// (access was never granted - the stamp is only ever set the first time a password is set via
    /// <c>GrantEmployeeAccess</c>) used to reach <c>UserManager.AddToRoleAsync</c> and throw. Access
    /// that was later revoked bumps the stamp rather than nulling it, so a revoked employee still
    /// accepts roles as before.</summary>
    public static readonly Error AccessNotGranted = Error.Conflict(
        "Employee.AccessNotGranted", "This employee must be granted system access before a role can be assigned.");

    /// <summary>RV1 (HR-H2, N8): the G6 rule extended to credentials and roles - without
    /// <c>Identity.Roles.AssignPermissions</c>, an actor can't reset the password of, grant access
    /// to, or change the roles of an employee holding any permission the actor lacks.</summary>
    public static readonly Error CannotManageMorePrivileged = Error.Forbidden(
        "Employee.CannotManageMorePrivileged",
        "This employee holds permissions you do not hold; ask an administrator.");

    /// <summary>RV1 (HR-H2): a grant on an account that already has access used to replace its
    /// password silently, without <c>MustChangePassword</c>. A new password goes through reset.</summary>
    public static readonly Error AlreadyHasAccess = Error.Conflict(
        "Employee.AlreadyHasAccess", "This employee already has system access; use a password reset instead.");

    public static Error PasswordSetFailed(string description) =>
        Error.FromException("Employee.PasswordSetFailed", description);

    // H13 - file upload/remove.
    public static readonly Error ExtensionNotAllowed = Error.BadRequest(
        "Employee.ExtensionNotAllowed", "This file extension is not allowed for this upload.");

    public static readonly Error ProfileImageTooLarge = Error.BadRequest(
        "Employee.ProfileImageTooLarge", "The profile image exceeds the maximum allowed size.");

    public static readonly Error ContractTooLarge = Error.BadRequest(
        "Employee.ContractTooLarge", "The contract file exceeds the maximum allowed size.");

    /// <summary>The file's bytes don't match its extension's signature - e.g. an executable
    /// renamed <c>.png</c>. Ported from a real, load-bearing source check
    /// (<c>FileStorage.cs</c>'s magic-byte validation) that neither FR-EMP-002/003 nor FR §21
    /// mention, found by H13's own research pass rather than assumed from the docs.</summary>
    public static readonly Error ContentMismatch = Error.BadRequest(
        "Employee.ContentMismatch", "The file's content does not match its extension.");

    public static readonly Error EmptyFile = Error.BadRequest("Employee.EmptyFile", "The uploaded file is empty.");

    public static readonly Error FileNotFound = Error.NotFound("Employee.FileNotFound", "No such file exists for this employee.");
}
