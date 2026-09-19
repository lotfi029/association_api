namespace Hr.Contracts;

/// <summary>
/// Identity permission constants - not "HR.*" because they are not HR-domain concepts; the HR
/// module owns Identity in this codebase (Association's D4), so it declares them, but the
/// permission string begins "Identity." on purpose (FR §4.1's "Shared permissions" list).
/// </summary>
public static class IdentityPermissions
{
    public static class Roles
    {
        public const string View = "Identity.Roles.View";
        public const string Create = "Identity.Roles.Create";
        public const string Update = "Identity.Roles.Update";
        public const string Delete = "Identity.Roles.Delete";
        public const string AssignPermissions = "Identity.Roles.AssignPermissions";
    }

    public static class PasswordPolicy
    {
        public const string View = "Identity.PasswordPolicy.View";
        public const string Update = "Identity.PasswordPolicy.Update";
    }

    /// <summary>Was <c>HR.AccessConfig.*</c> in Association - renamed because login access
    /// policy is not an HR concept, and the rename costs nothing while the catalog is being
    /// reseeded anyway (no permission-catalog table survives the H1 scope trim to carry the old
    /// name forward).</summary>
    public static class AccessPolicy
    {
        public const string View = "Identity.AccessPolicy.View";
        public const string Update = "Identity.AccessPolicy.Update";
    }
}
