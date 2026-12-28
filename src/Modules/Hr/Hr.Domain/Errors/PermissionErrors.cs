using SharedKernel;

namespace Hr.Domain.Errors;

/// <summary>FR-ROL-009's guard rails G5-G8.</summary>
internal static class PermissionErrors
{
    public static readonly Error UnknownPermission =
        Error.BadRequest("Permission.Unknown", "This permission is not registered.");

    public static readonly Error CannotModifyOwnOverrides =
        Error.Conflict("Permission.CannotModifyOwnOverrides", "You cannot modify your own permission overrides.");

    public static readonly Error CannotGrantPermissionYouLack = Error.Conflict(
        "Permission.CannotGrantPermissionYouLack",
        "You cannot grant a permission you do not hold yourself, unless you hold Identity.Roles.AssignPermissions.");

    /// <summary>Ending a denial hands the permission back, so it follows the same rule as granting one.</summary>
    public static readonly Error CannotLiftDenialYouLack = Error.Conflict(
        "Permission.CannotLiftDenialYouLack",
        "You cannot lift the denial of a permission you do not hold, or end it earlier; ask an administrator.");

    public static readonly Error ExpiryMustBeInFuture =
        Error.BadRequest("Permission.ExpiryMustBeInFuture", "ExpiresAt must be in the future.");

    public static readonly Error LastAssignPermissionsHolder = Error.Conflict(
        "Permission.LastAssignPermissionsHolder",
        "This would leave no enabled employee holding Identity.Roles.AssignPermissions, or hold it only temporarily.");

    public static readonly Error ReasonRequired =
        Error.BadRequest("Permission.ReasonRequired", "A reason is required for this change.");

    public static readonly Error NoOverride =
        Error.NotFound("Permission.NoOverride", "This employee has no override for this permission to reset.");
}
