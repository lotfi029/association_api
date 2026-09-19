namespace Hr.Contracts;

/// <summary>
/// The signed-in employee's identity and manager scope, as seen by a handler - the HR-specific
/// half of "who is calling", alongside <c>BuildingBlocks.ICurrentUser</c>'s generic
/// permission/authentication surface. Declared here in H1 (interface only - it costs nothing
/// alongside the entities); implemented as <c>EmployeeContext</c> in <c>Hr.Infrastructure</c> in
/// H8, registered scoped (per-request) alongside the scope decorator and <c>ApplyScope</c> - see
/// CLAUDE.md's "Session-plan correction" note for why this moved from the plan's original B4.
/// </summary>
public interface IEmployeeContext
{
    Guid EmployeeId { get; }

    /// <summary>Departments this user manages (<c>Department.ManagerId</c>) - drives
    /// <c>ApplyScope</c>'s department branch (FR-SCP-001, BR-012).</summary>
    IReadOnlyCollection<Guid> ManagedDepartmentIds { get; }

    /// <summary>
    /// True when the user's only grant of <paramref name="permission"/> comes from the
    /// <see cref="SystemRoleNames.Manager"/> role - a direct user-level grant, or a grant from
    /// any other role, makes it org-wide instead. Checked by role NAME deliberately: only the
    /// built-in Manager role is intrinsically scope-limiting; a custom role holding the same
    /// permission grants it org-wide.
    /// <para>
    /// Resolved over the full implication chain, not direct role claims alone - a role granting
    /// only <c>HR.Employees.Update</c> (which implies <c>.View</c>) must still be found as the
    /// sole granting role for <c>.View</c>, or a manager holding only <c>.Update</c> leaks the
    /// whole organisation's employee list.
    /// </para>
    /// </summary>
    bool IsScopeLimitedFor(string permission);
}
