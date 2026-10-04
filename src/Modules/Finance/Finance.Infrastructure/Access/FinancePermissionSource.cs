using BuildingBlocks.Access;
using Finance.Contracts;

namespace Finance.Infrastructure.Access;

/// <summary>Declares the 39 Finance permissions (plan §4 + rev. 2 §4), <c>Module: "Finance"</c> throughout. Every non-View
/// action is <c>ImpliedBy</c> its group's View. Dangerous: <see cref="FinancePermissions.Funds.AllFunds"/>, and rev. 2's
/// <see cref="FinancePermissions.Loans.WriteOff"/>, <see cref="FinancePermissions.Entries.Free"/>,
/// <see cref="FinancePermissions.Assets.Depreciate"/>. The catalog goes from 184 to 200.</summary>
internal sealed class FinancePermissionSource : IPermissionSource
{
    public int ExpectedCount => 39;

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

        Def(FinancePermissions.Loans.View, "Loans", "View", "عرض القروض الحسنة", "View interest-free loans"),
        Def(FinancePermissions.Loans.Manage, "Loans", "Manage", "تسجيل القروض والمستفيدين وطلب الصرف", "Register loans and borrowers, request payouts", impliedBy: FinancePermissions.Loans.View),
        Def(FinancePermissions.Loans.Collect, "Loans", "Collect", "تحصيل الأقساط وسجل التواصل", "Collect installments and log contacts", impliedBy: FinancePermissions.Loans.View),
        Def(FinancePermissions.Loans.Approve, "Loans", "Approve", "اعتماد القروض المتزامنة ومراجعة التحصيلات", "Approve concurrent loans and review collections", impliedBy: FinancePermissions.Loans.View),
        Def(FinancePermissions.Loans.WriteOff, "Loans", "WriteOff", "طلب إعفاء من المتبقي", "Request a write-off of the remaining balance", isDangerous: true, impliedBy: FinancePermissions.Loans.View),
        Def(FinancePermissions.Loans.Setup, "Loans", "Setup", "إعدادات القروض وأنواع التمويل", "Loan settings and funding types", impliedBy: FinancePermissions.Loans.View),

        Def(FinancePermissions.Entries.View, "Entries", "View", "عرض التسويات البسيطة", "View simple entries"),
        Def(FinancePermissions.Entries.Create, "Entries", "Create", "تسجيل تسوية بسيطة", "Record a simple entry", impliedBy: FinancePermissions.Entries.View),
        Def(FinancePermissions.Entries.Approve, "Entries", "Approve", "اعتماد التسويات", "Approve simple entries", impliedBy: FinancePermissions.Entries.View),
        Def(FinancePermissions.Entries.Free, "Entries", "Free", "الإعفاء والتسوية الحرة", "Forgive and free entries", isDangerous: true, impliedBy: FinancePermissions.Entries.View),

        Def(FinancePermissions.Assets.View, "Assets", "View", "عرض الأصول الثابتة", "View fixed assets"),
        Def(FinancePermissions.Assets.Manage, "Assets", "Manage", "إدارة الأصول الثابتة", "Manage fixed assets", impliedBy: FinancePermissions.Assets.View),
        Def(FinancePermissions.Assets.Dispose, "Assets", "Dispose", "استبعاد أصل", "Dispose of an asset", impliedBy: FinancePermissions.Assets.View),
        Def(FinancePermissions.Assets.Depreciate, "Assets", "Depreciate", "تشغيل نقص القيمة الشهري", "Run monthly depreciation", isDangerous: true, impliedBy: FinancePermissions.Assets.View),

        Def(FinancePermissions.Payroll.View, "Payroll", "View", "عرض ترحيل الرواتب", "View payroll postings"),
        Def(FinancePermissions.Payroll.Post, "Payroll", "Post", "ترحيل الرواتب", "Post payroll", impliedBy: FinancePermissions.Payroll.View),
    ];

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr, string? labelEn = null,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Finance", entity, action, labelAr, labelEn, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
