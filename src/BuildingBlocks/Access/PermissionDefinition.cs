namespace BuildingBlocks.Access;

/// <summary>
/// One permission, as declared by a module's own <see cref="IPermissionSource"/>. Promoted out of
/// Hr.Domain (N0.1) so a second module can declare its own permissions into the same aggregated
/// <see cref="IPermissionRegistry"/> - with one module in the solution there was no cross-module
/// catalog to sync into; with two, this is that catalog's row shape.
/// </summary>
/// <param name="Permission">Full identifier, e.g. "HR.Employees.Create". Storage format - never
/// changes once shipped.</param>
/// <param name="Module">The permission string's first segment: "HR", "Identity", "Settings",
/// "Inventory".</param>
/// <param name="Entity">Second segment; the middle level of an admin tree, e.g. "Employees".</param>
/// <param name="Action">Single verb: "View", "Create", "Approve", ...</param>
/// <param name="LabelAr">Arabic label. Required - the UI is Arabic-first.</param>
/// <param name="LabelEn">Optional English label.</param>
/// <param name="IsDangerous">For actions a careless tick should not grant quietly - status
/// changes, access revocation, permission assignment.</param>
/// <param name="ImpliedBy">A prerequisite this permission adds at evaluation time, e.g.
/// <c>HR.Employees.Update</c> implies <c>HR.Employees.View</c>. Applied on read; stored claims
/// are never rewritten. An explicit deny of the implied permission still wins.</param>
public sealed record PermissionDefinition(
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
