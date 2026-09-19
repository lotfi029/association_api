using SharedKernel;

namespace Hr.Domain.Errors;

/// <summary>FR-ROL-009's guard rails G2/G4.</summary>
internal static class RoleErrors
{
    public static readonly Error NotFound = Error.NotFound("Role.NotFound", "Role was not found.");

    public static readonly Error SystemRoleCannotBeRenamed =
        Error.Conflict("Role.SystemRoleCannotBeRenamed", "A system role cannot be renamed.");

    public static readonly Error SystemRoleCannotBeDeleted =
        Error.Conflict("Role.SystemRoleCannotBeDeleted", "A system role cannot be deleted.");

    public static readonly Error HasMembers =
        Error.Conflict("Role.HasMembers", "This role still has members; reassign them before deleting it.");

    public static readonly Error LastAssignPermissionsHolder = Error.Conflict(
        "Role.LastAssignPermissionsHolder",
        "This would leave no enabled employee holding Identity.Roles.AssignPermissions.");
}
