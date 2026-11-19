namespace Hr.Contracts;

/// <summary>
/// Permission constants the HR side of this module owns, referenced by symbol - never as a bare
/// string. Source: Association's FR §4.1 (56 constants), trimmed to the 34 that survive the
/// out-of-scope cut (Schedules 4, Attendance 5, Devices 4, Biometric 3, Holidays 4, Reports 2,
/// Dashboard 2 = 24 removed). <c>HR.AccessConfig.*</c> is renamed <see cref="IdentityPermissions.AccessPolicy"/> -
/// login access policy is not an HR concept. Total across <see cref="HrPermissions"/>,
/// <see cref="IdentityPermissions"/> and <see cref="SettingsPermissions"/>: 38 (LEAVE-2/C8 -
/// down from 41: the 3 <c>HR.LeaveTypes.*</c> constants removed with the leave-type lookup table
/// itself, <c>HR.Leaves.OverrideBalance</c> renamed to <see cref="Leaves.SetEntitlement"/> since
/// it now gates only the per-employee entitlement override, not an approve-over-budget escape
/// hatch). HR-REDESIGN (2026-11): the 8 <c>HR.Leaves.*</c> constants are removed with the leave
/// feature (owner decision) - 30.
/// </summary>
public static class HrPermissions
{
    public static class Employees
    {
        public const string View = "HR.Employees.View";
        public const string Create = "HR.Employees.Create";
        public const string Update = "HR.Employees.Update";
        public const string UpdateIdentity = "HR.Employees.UpdateIdentity";
        public const string ChangeStatus = "HR.Employees.ChangeStatus";
        public const string UploadProfileImage = "HR.Employees.UploadProfileImage";
        public const string RemoveProfileImage = "HR.Employees.RemoveProfileImage";
        public const string UploadContract = "HR.Employees.UploadContract";
        public const string RemoveContract = "HR.Employees.RemoveContract";
        public const string GrantAccess = "HR.Employees.GrantAccess";
        public const string RevokeAccess = "HR.Employees.RevokeAccess";
        public const string ResetPassword = "HR.Employees.ResetPassword";
        public const string Unlock = "HR.Employees.Unlock";
        public const string AssignRoles = "HR.Employees.AssignRoles";
        public const string AssignPermissions = "HR.Employees.AssignPermissions";
    }

    public static class Departments
    {
        public const string View = "HR.Departments.View";
        public const string Create = "HR.Departments.Create";
        public const string Update = "HR.Departments.Update";
        public const string AssignManager = "HR.Departments.AssignManager";
    }
}
