namespace Hr.Contracts;

/// <summary>The four seeded, <c>IsSystemRole</c> role names (FR-ROL-001, H6's seeder).
/// Referenced by symbol - a role name is as much an external contract as a permission string once
/// scope-limitation logic depends on it (<see cref="Manager"/> is checked by name in H8's
/// <c>IEmployeeContext.IsScopeLimitedFor</c>).</summary>
public static class SystemRoleNames
{
    public const string Admin = "Admin";
    public const string HR = "HR";
    public const string Manager = "Manager";
    public const string Employee = "Employee";
}
