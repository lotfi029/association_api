namespace Hr.Domain.Access;

/// <summary>
/// One permission, as declared by <c>HrPermissions</c>/<c>IdentityPermissions</c> (Hr.Contracts).
/// With one module in this solution, there is no cross-module catalog to sync into - this record
/// (and <see cref="IPermissionRegistry"/>) lives entirely inside <c>Hr.Domain</c>, built once at
/// startup (H3) from the permission constants.
/// </summary>
/// <param name="Permission">Full identifier, e.g. "HR.Employees.Create". Storage format - never
/// changes once shipped.</param>
/// <param name="Module">The permission string's first segment: "HR", "Identity", "Settings".</param>
/// <param name="Entity">Second segment; the middle level of an admin tree, e.g. "Employees".</param>
/// <param name="Action">Single verb: "View", "Create", "Approve", ...</param>
/// <param name="LabelAr">Arabic label. Required - the UI is Arabic-first.</param>
/// <param name="LabelEn">Optional English label.</param>
/// <param name="IsDangerous">For actions a careless tick should not grant quietly - status
/// changes, access revocation, permission assignment.</param>
/// <param name="ImpliedBy">A prerequisite this permission adds at evaluation time, e.g.
/// <c>HR.Employees.Update</c> implies <c>HR.Employees.View</c>. Applied on read; stored claims
/// are never rewritten. An explicit deny of the implied permission still wins.</param>
internal sealed record PermissionDefinition(
    string Permission,
    string Module,
    string Entity,
    string Action,
    string LabelAr,
    string? LabelEn = null,
    bool IsDangerous = false,
    string? ImpliedBy = null)
{
    public string Permission { get; } = RequireNotBlank(Permission);
    public string Module { get; } = RequireNotBlank(Module);
    public string Entity { get; } = RequireNotBlank(Entity);
    public string Action { get; } = RequireNotBlank(Action);
    public string LabelAr { get; } = RequireNotBlank(LabelAr);

    private static string RequireNotBlank(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value;
    }
}
