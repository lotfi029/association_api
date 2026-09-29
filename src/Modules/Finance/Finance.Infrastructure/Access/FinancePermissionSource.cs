using BuildingBlocks.Access;
using Finance.Contracts;

namespace Finance.Infrastructure.Access;

/// <summary>Declares the 23 Finance permissions (plan §4), <c>Module: "Finance"</c> throughout. Every non-View action is
/// <c>ImpliedBy</c> its group's View; <see cref="FinancePermissions.Funds.AllFunds"/> is <c>IsDangerous</c>. The catalog
/// goes from 161 to 184.</summary>
internal sealed class FinancePermissionSource : IPermissionSource
{
    public int ExpectedCount => 23;

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        Def(FinancePermissions.Funds.View, "Funds", "View", "عرض الصناديق", "View funds"),
        Def(FinancePermissions.Funds.Manage, "Funds", "Manage", "إدارة الصناديق", "Manage funds", impliedBy: FinancePermissions.Funds.View),
        Def(FinancePermissions.Funds.AssignAccess, "Funds", "AssignAccess", "تحديد صلاحية الوصول للصناديق", "Assign fund access", impliedBy: FinancePermissions.Funds.View),
        Def(FinancePermissions.Funds.AllFunds, "Funds", "AllFunds", "الوصول إلى جميع الصناديق", "Access every fund", isDangerous: true, impliedBy: FinancePermissions.Funds.View),

        Def(FinancePermissions.Accounts.View, "Accounts", "View", "عرض الخزائن والحسابات البنكية", "View cash and bank accounts"),
        Def(FinancePermissions.Accounts.Manage, "Accounts", "Manage", "إدارة الخزائن والحسابات البنكية", "Manage cash and bank accounts", impliedBy: FinancePermissions.Accounts.View),

        Def(FinancePermissions.Categories.View, "Categories", "View", "عرض بنود الإيرادات والمصروفات", "View income and expense categories"),
        Def(FinancePermissions.Categories.Manage, "Categories", "Manage", "إدارة بنود الإيرادات والمصروفات", "Manage income and expense categories", impliedBy: FinancePermissions.Categories.View),

        Def(FinancePermissions.Transactions.View, "Transactions", "View", "عرض الحركات المالية", "View money transactions"),
        Def(FinancePermissions.Transactions.Create, "Transactions", "Create", "تسجيل حركة مالية", "Record a money transaction", impliedBy: FinancePermissions.Transactions.View),
        Def(FinancePermissions.Transactions.Submit, "Transactions", "Submit", "تقديم الحركة للاعتماد", "Submit a transaction for approval", impliedBy: FinancePermissions.Transactions.View),
        Def(FinancePermissions.Transactions.Approve, "Transactions", "Approve", "اعتماد أو رفض الحركات", "Approve or reject transactions", impliedBy: FinancePermissions.Transactions.View),
        Def(FinancePermissions.Transactions.Cancel, "Transactions", "Cancel", "إلغاء الحركة", "Cancel a transaction", impliedBy: FinancePermissions.Transactions.View),
        Def(FinancePermissions.Transactions.Reverse, "Transactions", "Reverse", "عكس حركة معتمدة", "Reverse an approved transaction", impliedBy: FinancePermissions.Transactions.View),

        Def(FinancePermissions.Sponsorships.View, "Sponsorships", "View", "عرض الكفالات", "View sponsorships"),
        Def(FinancePermissions.Sponsorships.Manage, "Sponsorships", "Manage", "إدارة الكفالات", "Manage sponsorships", impliedBy: FinancePermissions.Sponsorships.View),
        Def(FinancePermissions.Sponsorships.RecordPayment, "Sponsorships", "RecordPayment", "تسجيل دفعة كفالة", "Record a sponsorship payment", impliedBy: FinancePermissions.Sponsorships.View),

        Def(FinancePermissions.Reconciliation.View, "Reconciliation", "View", "عرض التسويات والجرد", "View reconciliations"),
        Def(FinancePermissions.Reconciliation.Prepare, "Reconciliation", "Prepare", "إعداد التسوية أو الجرد", "Prepare a reconciliation", impliedBy: FinancePermissions.Reconciliation.View),
        Def(FinancePermissions.Reconciliation.Approve, "Reconciliation", "Approve", "اعتماد التسوية", "Approve a reconciliation", impliedBy: FinancePermissions.Reconciliation.View),

        Def(FinancePermissions.Reports.View, "Reports", "View", "عرض التقارير المالية", "View finance reports"),
        Def(FinancePermissions.Reports.Export, "Reports", "Export", "تصدير التقارير المالية", "Export finance reports", impliedBy: FinancePermissions.Reports.View),

        Def(FinancePermissions.Dashboard.View, "Dashboard", "View", "عرض لوحة المالية", "View the finance dashboard"),
    ];

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr, string? labelEn = null,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Finance", entity, action, labelAr, labelEn, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
