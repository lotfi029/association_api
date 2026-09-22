using BuildingBlocks.Access;
using Hr.Contracts;

namespace Hr.Infrastructure.Access;

/// <summary>
/// This module's 38 permission constants (LEAVE-2/C8: down from 41 - see
/// <see cref="HrPermissions"/>'s own doc comment), declared into the aggregated
/// <see cref="PermissionRegistry"/> (N0.1 - promoted from this class's own former home as
/// <c>PermissionRegistry</c>'s hardcoded constructor list). Registered as <c>IPermissionSource</c>
/// in <c>HrModule.Register</c>.
/// <para>
/// <b>The <c>ImpliedBy</c> set is an extrapolation, not a transcription.</b> ACCESS-MANAGEMENT.md
/// §6.3 gives exactly three worked examples (<c>HR.Employees.Update</c>/<c>.ChangeStatus</c>
/// ImpliedBy <c>.View</c>, <c>HR.Leaves.Approve</c> ImpliedBy <c>.View</c>) and states them as
/// "e.g.", not as an exhaustive list. The rule applied consistently here: every action that only
/// makes sense once the actor can already see the resource implies that resource's own
/// <c>.View</c>. Two deliberate exceptions, both load-bearing: <c>HR.Leaves.Request</c> and
/// <c>HR.Leaves.Cancel</c> do NOT imply <c>HR.Leaves.View</c> - FR-ROL-001 grants both to the base
/// Employee role without granting <c>.View</c> (an employee requests and cancels their own leave
/// without being able to browse everyone else's), and implying <c>.View</c> from either would grant
/// every employee org-wide leave visibility the moment they hold a permission the seeded role
/// already gives them.
/// </para>
/// </summary>
internal sealed class HrPermissionSource : IPermissionSource
{
    public int ExpectedCount => 38;

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        Def(HrPermissions.Employees.View, "HR", "Employees", "View", "عرض الموظفين"),
        Def(HrPermissions.Employees.Create, "HR", "Employees", "Create", "إنشاء موظف"),
        Def(HrPermissions.Employees.Update, "HR", "Employees", "Update", "تعديل بيانات موظف", impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.UpdateIdentity, "HR", "Employees", "UpdateIdentity", "تعديل الرقم القومي/رقم الموظف", isDangerous: true, impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.ChangeStatus, "HR", "Employees", "ChangeStatus", "تغيير حالة موظف", isDangerous: true, impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.UploadProfileImage, "HR", "Employees", "UploadProfileImage", "رفع صورة شخصية", impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.RemoveProfileImage, "HR", "Employees", "RemoveProfileImage", "حذف صورة شخصية", impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.UploadContract, "HR", "Employees", "UploadContract", "رفع مستند العقد", impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.RemoveContract, "HR", "Employees", "RemoveContract", "حذف مستند العقد", impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.GrantAccess, "HR", "Employees", "GrantAccess", "منح صلاحية الدخول", isDangerous: true, impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.RevokeAccess, "HR", "Employees", "RevokeAccess", "إلغاء صلاحية الدخول", isDangerous: true, impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.ResetPassword, "HR", "Employees", "ResetPassword", "إعادة تعيين كلمة المرور", isDangerous: true, impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.Unlock, "HR", "Employees", "Unlock", "فك القفل", impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.AssignRoles, "HR", "Employees", "AssignRoles", "إسناد الأدوار", isDangerous: true, impliedBy: HrPermissions.Employees.View),
        Def(HrPermissions.Employees.AssignPermissions, "HR", "Employees", "AssignPermissions", "إسناد الصلاحيات", isDangerous: true, impliedBy: HrPermissions.Employees.View),

        Def(HrPermissions.Departments.View, "HR", "Departments", "View", "عرض الأقسام"),
        Def(HrPermissions.Departments.Create, "HR", "Departments", "Create", "إنشاء قسم"),
        Def(HrPermissions.Departments.Update, "HR", "Departments", "Update", "تعديل قسم", impliedBy: HrPermissions.Departments.View),
        Def(HrPermissions.Departments.AssignManager, "HR", "Departments", "AssignManager", "إسناد مدير القسم", isDangerous: true, impliedBy: HrPermissions.Departments.View),

        Def(HrPermissions.Leaves.View, "HR", "Leaves", "View", "عرض الإجازات"),
        Def(HrPermissions.Leaves.ViewOwn, "HR", "Leaves", "ViewOwn", "عرض إجازاتي"),
        Def(HrPermissions.Leaves.Create, "HR", "Leaves", "Create", "إنشاء إجازة لموظف"),
        Def(HrPermissions.Leaves.Request, "HR", "Leaves", "Request", "طلب إجازة"),
        Def(HrPermissions.Leaves.Approve, "HR", "Leaves", "Approve", "الموافقة على إجازة", isDangerous: true, impliedBy: HrPermissions.Leaves.View),
        Def(HrPermissions.Leaves.Reject, "HR", "Leaves", "Reject", "رفض إجازة", isDangerous: true, impliedBy: HrPermissions.Leaves.View),
        Def(HrPermissions.Leaves.Cancel, "HR", "Leaves", "Cancel", "إلغاء إجازة"),
        Def(HrPermissions.Leaves.SetEntitlement, "HR", "Leaves", "SetEntitlement", "تحديد رصيد الإجازة", isDangerous: true, impliedBy: HrPermissions.Leaves.View),

        Def(IdentityPermissions.Roles.View, "Identity", "Roles", "View", "عرض الأدوار"),
        Def(IdentityPermissions.Roles.Create, "Identity", "Roles", "Create", "إنشاء دور"),
        Def(IdentityPermissions.Roles.Update, "Identity", "Roles", "Update", "تعديل دور", impliedBy: IdentityPermissions.Roles.View),
        Def(IdentityPermissions.Roles.Delete, "Identity", "Roles", "Delete", "حذف دور", isDangerous: true, impliedBy: IdentityPermissions.Roles.View),
        Def(IdentityPermissions.Roles.AssignPermissions, "Identity", "Roles", "AssignPermissions", "إسناد الصلاحيات لدور", isDangerous: true, impliedBy: IdentityPermissions.Roles.View),

        Def(IdentityPermissions.PasswordPolicy.View, "Identity", "PasswordPolicy", "View", "عرض سياسة كلمة المرور"),
        Def(IdentityPermissions.PasswordPolicy.Update, "Identity", "PasswordPolicy", "Update", "تعديل سياسة كلمة المرور", isDangerous: true, impliedBy: IdentityPermissions.PasswordPolicy.View),

        Def(IdentityPermissions.AccessPolicy.View, "Identity", "AccessPolicy", "View", "عرض سياسة الدخول"),
        Def(IdentityPermissions.AccessPolicy.Update, "Identity", "AccessPolicy", "Update", "تعديل سياسة الدخول", isDangerous: true, impliedBy: IdentityPermissions.AccessPolicy.View),

        Def(SettingsPermissions.View, "Settings", "Settings", "View", "عرض الإعدادات"),
        Def(SettingsPermissions.Update, "Settings", "Settings", "Update", "تعديل الإعدادات", isDangerous: true, impliedBy: SettingsPermissions.View),
    ];

    private static PermissionDefinition Def(
        string permission, string module, string entity, string action, string labelAr,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, module, entity, action, labelAr, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
