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

    // HR-REDESIGN (2026-11): Identity.PasswordPolicy.* and Identity.AccessPolicy.* are removed
    // (owner decision). The password policy values stay in hr.Settings and are still enforced.
}
