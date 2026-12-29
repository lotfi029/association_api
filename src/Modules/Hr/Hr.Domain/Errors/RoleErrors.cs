using SharedKernel;

namespace Hr.Domain.Errors;

/// <summary>FR-ROL-009's guard rails G2/G4.</summary>
internal static class RoleErrors
{
    public static readonly Error NotFound = Error.NotFound("Role.NotFound", "Role was not found.");

    public static readonly Error DefaultRoleCannotBeDeleted =
        Error.Conflict("Role.DefaultRoleCannotBeDeleted", "A default role cannot be deleted.");

    public static readonly Error DefaultRoleCodeIsFixed =
        Error.Conflict("Role.DefaultRoleCodeIsFixed", "The code name of a default role cannot be changed.");

    public static readonly Error HasMembers =
        Error.Conflict("Role.HasMembers", "This role still has members; reassign them before deleting it.");

    public static readonly Error LastAssignPermissionsHolder = Error.Conflict(
        "Role.LastAssignPermissionsHolder",
        "This would leave no enabled employee holding Identity.Roles.AssignPermissions.");

    public static readonly Error AdminMustKeepAssignPermissions = Error.Forbidden(
        "Role.AdminMustKeepAssignPermissions",
        "The Admin role cannot lose Identity.Roles.AssignPermissions.");

    public static readonly Error CannotModifyOwnRoles =
        Error.Forbidden("Role.CannotModifyOwnRoles", "You cannot modify your own roles.");

    public static readonly Error CannotElevateOwnRole = Error.Forbidden(
        "Role.CannotElevateOwnRole",
        "You cannot add a permission to a role you belong to without Identity.Roles.AssignPermissions.");

    public static readonly Error CannotGrantBeyondOwnPermissions = Error.Forbidden(
        "Role.CannotGrantBeyondOwnPermissions",
        "You cannot grant a role a permission you do not hold yourself.");

    public static readonly Error AddedRoleNeedsAssignPermissions = Error.Forbidden(
        "Role.AddedRoleNeedsAssignPermissions",
        "Only someone holding Identity.Roles.AssignPermissions can give or remove a role the association added.");

    public static Error UnknownPermission(string permission) => Error.BadRequest(
        "Role.UnknownPermission", $"'{permission}' is not a registered permission.");

    public static readonly Error DuplicateName =
        Error.Conflict("Role.DuplicateName", "A role with this name already exists.");

    public static readonly Error DuplicateNameAr =
        Error.Conflict("Role.DuplicateNameAr", "Another role already has this Arabic name.");

    /// <summary>association_docs#265: the version the save names is not the role's current one.</summary>
    public static readonly Error Stale =
        Error.Conflict("Role.Stale", "The role was changed after it was opened, so nothing was saved.");

    public static readonly Error CreateFailed = Error.BadRequest("Role.CreateFailed", "The role could not be created.");

    public static readonly Error UpdateFailed = Error.BadRequest("Role.UpdateFailed", "The role could not be saved.");

    public static readonly Error DeleteFailed = Error.BadRequest("Role.DeleteFailed", "The role could not be deleted.");

    public static readonly Error AssignFailed = Error.BadRequest("Role.AssignFailed", "The role could not be given.");

    public static readonly Error RemoveFailed = Error.BadRequest("Role.RemoveFailed", "The role could not be removed.");

    public static readonly Error AlreadyMember =
        Error.Conflict("Role.AlreadyMember", "This employee already holds this role.");

    public static readonly Error NotMember =
        Error.Conflict("Role.NotMember", "This employee does not hold this role.");
}
