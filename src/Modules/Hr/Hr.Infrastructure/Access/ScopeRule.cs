using Hr.Contracts;

namespace Hr.Infrastructure.Access;

/// <summary>Whether what a person holds reaches everyone, or only their own departments: one rule for the signed-in caller
/// (<see cref="EmployeeContext"/>) and for the people a notification may reach (<see cref="DepartmentReach"/>).</summary>
internal static class ScopeRule
{
    // A direct per-user grant (H5's UserPermissionOverride) is never scope-limited,
    // regardless of what role also grants it - matches the source: an explicit personal
    // grant is org-wide by construction, not inherited scope-limiting from a role.
    //
    // RV1 (HR-H3, N7): the Employee role is not an elevated grant - it holds only self-service
    // permissions (none since HR-REDESIGN removed the leave ones), so it never widens scope on its own.
    // Limited = the granting roles minus Employee are empty (an Employee-only grant is
    // self-scoped, as ApplyScope already is for a user who manages no department) or exactly
    // {Manager}. Before RV1 only exactly {Manager} was limited, so {Employee} and
    // {Manager, Employee} were org-wide. A permission no role grants (held only by
    // implication from a direct override) stays not limited, as before.

    /// <param name="grantingRoles">The names of the person's roles that grant the permission, directly or by implication.</param>
    /// <param name="grantedDirectly">A live exception grants them the permission itself.</param>
    public static bool IsLimited(IReadOnlySet<string>? grantingRoles, bool grantedDirectly) =>
        !grantedDirectly && grantingRoles is { Count: > 0 } && grantingRoles.All(r => r is SystemRoleNames.Employee or SystemRoleNames.Manager);
}
