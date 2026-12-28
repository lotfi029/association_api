using BuildingBlocks.Access;
using Finance.Contracts;

namespace Finance.Infrastructure.Access;

/// <summary>Declares the 25 Finance permissions (APPROVALS-REMOVED: no Approve permission; RAP 2026-12: no Assets or Payroll
/// group, -6; simple entries and party accounts, -4) (plan §4 + rev. 2 §4), <c>Module: "Finance"</c> throughout. Every non-View action is <c>ImpliedBy</c> its
/// group's View. Dangerous: <see cref="FinancePermissions.Funds.AllFunds"/>, <see cref="FinancePermissions.Funds.AllowNegative"/>, and rev. 2's
/// <see cref="FinancePermissions.Loans.WriteOff"/>.</summary>
internal sealed class FinancePermissionSource : IPermissionSource
{
    public int ExpectedCount => 25; // association_docs#224, #225: - Entries.*, PartyAccounts.Move

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        Def(FinancePermissions.Funds.View, "Funds", "View", "عرض الصناديق"),
        Def(FinancePermissions.Funds.Manage, "Funds", "Manage", "إدارة الصناديق", impliedBy: FinancePermissions.Funds.View),
        Def(FinancePermissions.Funds.AssignAccess, "Funds", "AssignAccess", "تحديد صلاحية الوصول للصناديق", impliedBy: FinancePermissions.Funds.View),
        Def(FinancePermissions.Funds.AllFunds, "Funds", "AllFunds", "الوصول إلى جميع الصناديق", isDangerous: true, impliedBy: FinancePermissions.Funds.View),
        Def(FinancePermissions.Funds.AllowNegative, "Funds", "AllowNegative", "تحديد الصناديق التي يسمح لها بالسالب", isDangerous: true, impliedBy: FinancePermissions.Funds.View),

        Def(FinancePermissions.Accounts.View, "Accounts", "View", "عرض الخزائن والحسابات البنكية"),
        Def(FinancePermissions.Accounts.Manage, "Accounts", "Manage", "إدارة الخزائن والحسابات البنكية", impliedBy: FinancePermissions.Accounts.View),

        Def(FinancePermissions.Categories.View, "Categories", "View", "عرض بنود الإيرادات والمصروفات"),
        Def(FinancePermissions.Categories.Manage, "Categories", "Manage", "إدارة بنود الإيرادات والمصروفات", impliedBy: FinancePermissions.Categories.View),

        Def(FinancePermissions.Transactions.View, "Transactions", "View", "عرض الحركات المالية"),
        Def(FinancePermissions.Transactions.Create, "Transactions", "Create", "تسجيل حركة مالية", impliedBy: FinancePermissions.Transactions.View),
        Def(FinancePermissions.Transactions.Submit, "Transactions", "Submit", "ترحيل المستندات", impliedBy: FinancePermissions.Transactions.View),
        Def(FinancePermissions.Transactions.Cancel, "Transactions", "Cancel", "إلغاء الحركة", impliedBy: FinancePermissions.Transactions.View),
        Def(FinancePermissions.Transactions.Reverse, "Transactions", "Reverse", "عكس حركة مُرحّلة", impliedBy: FinancePermissions.Transactions.View),

        Def(FinancePermissions.Reconciliation.View, "Reconciliation", "View", "عرض الجرد والمطابقة"),
        Def(FinancePermissions.Reconciliation.Prepare, "Reconciliation", "Prepare", "إعداد الجرد والمطابقة وترحيلهما", impliedBy: FinancePermissions.Reconciliation.View),

        Def(FinancePermissions.Reports.View, "Reports", "View", "عرض التقارير المالية"),
        Def(FinancePermissions.Reports.Export, "Reports", "Export", "تصدير التقارير المالية", impliedBy: FinancePermissions.Reports.View),

        Def(FinancePermissions.Dashboard.View, "Dashboard", "View", "عرض لوحة المالية"),

        Def(FinancePermissions.Loans.View, "Loans", "View", "عرض القروض الحسنة"),
        Def(FinancePermissions.Loans.Manage, "Loans", "Manage", "تسجيل القروض وتفعيلها وصرفها", impliedBy: FinancePermissions.Loans.View),
        Def(FinancePermissions.Loans.Collect, "Loans", "Collect", "تحصيل الأقساط وسجل التواصل", impliedBy: FinancePermissions.Loans.View),
        Def(FinancePermissions.Loans.WriteOff, "Loans", "WriteOff", "إعفاء من المتبقي", isDangerous: true, impliedBy: FinancePermissions.Loans.View),
        Def(FinancePermissions.Loans.Setup, "Loans", "Setup", "إعدادات القروض وأنواع التمويل", impliedBy: FinancePermissions.Loans.View),

        Def(FinancePermissions.Settings.Manage, "Settings", "Manage", "إدارة إعدادات الحسابات"),
    ];

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Finance", entity, action, labelAr, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
