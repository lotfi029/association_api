using BuildingBlocks.Access;
using Finance.Contracts;

namespace Finance.Infrastructure.Access;

/// <summary>Declares the 44 Finance permissions (plan §4 + rev. 2 §4), <c>Module: "Finance"</c> throughout. Every non-View
/// action is <c>ImpliedBy</c> its group's View. Dangerous: <see cref="FinancePermissions.Funds.AllFunds"/>, and rev. 2's
/// <see cref="FinancePermissions.Loans.WriteOff"/>, <see cref="FinancePermissions.Entries.Free"/>,
/// <see cref="FinancePermissions.Assets.Depreciate"/>. The catalog goes from 184 to 200.</summary>
internal sealed class FinancePermissionSource : IPermissionSource
{
    public int ExpectedCount => 44;

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        Def(FinancePermissions.Funds.View, "Funds", "View", "عرض الصناديق"),
        Def(FinancePermissions.Funds.Manage, "Funds", "Manage", "إدارة الصناديق", impliedBy: FinancePermissions.Funds.View),
        Def(FinancePermissions.Funds.AssignAccess, "Funds", "AssignAccess", "تحديد صلاحية الوصول للصناديق", impliedBy: FinancePermissions.Funds.View),
        Def(FinancePermissions.Funds.AllFunds, "Funds", "AllFunds", "الوصول إلى جميع الصناديق", isDangerous: true, impliedBy: FinancePermissions.Funds.View),

        Def(FinancePermissions.Accounts.View, "Accounts", "View", "عرض الخزائن والحسابات البنكية"),
        Def(FinancePermissions.Accounts.Manage, "Accounts", "Manage", "إدارة الخزائن والحسابات البنكية", impliedBy: FinancePermissions.Accounts.View),

        Def(FinancePermissions.Categories.View, "Categories", "View", "عرض بنود الإيرادات والمصروفات"),
        Def(FinancePermissions.Categories.Manage, "Categories", "Manage", "إدارة بنود الإيرادات والمصروفات", impliedBy: FinancePermissions.Categories.View),

        Def(FinancePermissions.Transactions.View, "Transactions", "View", "عرض الحركات المالية"),
        Def(FinancePermissions.Transactions.Create, "Transactions", "Create", "تسجيل حركة مالية", impliedBy: FinancePermissions.Transactions.View),
        Def(FinancePermissions.Transactions.Submit, "Transactions", "Submit", "تقديم الحركة للاعتماد", impliedBy: FinancePermissions.Transactions.View),
        Def(FinancePermissions.Transactions.Approve, "Transactions", "Approve", "اعتماد أو رفض الحركات", impliedBy: FinancePermissions.Transactions.View),
        Def(FinancePermissions.Transactions.Cancel, "Transactions", "Cancel", "إلغاء الحركة", impliedBy: FinancePermissions.Transactions.View),
        Def(FinancePermissions.Transactions.Reverse, "Transactions", "Reverse", "عكس حركة معتمدة", impliedBy: FinancePermissions.Transactions.View),

        Def(FinancePermissions.Sponsorships.View, "Sponsorships", "View", "عرض الكفالات"),
        Def(FinancePermissions.Sponsorships.Manage, "Sponsorships", "Manage", "إدارة الكفالات", impliedBy: FinancePermissions.Sponsorships.View),
        Def(FinancePermissions.Sponsorships.RecordPayment, "Sponsorships", "RecordPayment", "تسجيل دفعة كفالة", impliedBy: FinancePermissions.Sponsorships.View),

        Def(FinancePermissions.Reconciliation.View, "Reconciliation", "View", "عرض التسويات والجرد"),
        Def(FinancePermissions.Reconciliation.Prepare, "Reconciliation", "Prepare", "إعداد التسوية أو الجرد", impliedBy: FinancePermissions.Reconciliation.View),
        Def(FinancePermissions.Reconciliation.Approve, "Reconciliation", "Approve", "اعتماد التسوية", impliedBy: FinancePermissions.Reconciliation.View),

        Def(FinancePermissions.Reports.View, "Reports", "View", "عرض التقارير المالية"),
        Def(FinancePermissions.Reports.Export, "Reports", "Export", "تصدير التقارير المالية", impliedBy: FinancePermissions.Reports.View),

        Def(FinancePermissions.Dashboard.View, "Dashboard", "View", "عرض لوحة المالية"),

        Def(FinancePermissions.Loans.View, "Loans", "View", "عرض القروض الحسنة"),
        Def(FinancePermissions.Loans.Manage, "Loans", "Manage", "تسجيل القروض والمستفيدين وطلب الصرف", impliedBy: FinancePermissions.Loans.View),
        Def(FinancePermissions.Loans.Collect, "Loans", "Collect", "تحصيل الأقساط وسجل التواصل", impliedBy: FinancePermissions.Loans.View),
        Def(FinancePermissions.Loans.Approve, "Loans", "Approve", "اعتماد القروض المتزامنة ومراجعة التحصيلات", impliedBy: FinancePermissions.Loans.View),
        Def(FinancePermissions.Loans.WriteOff, "Loans", "WriteOff", "طلب إعفاء من المتبقي", isDangerous: true, impliedBy: FinancePermissions.Loans.View),
        Def(FinancePermissions.Loans.Setup, "Loans", "Setup", "إعدادات القروض وأنواع التمويل", impliedBy: FinancePermissions.Loans.View),

        Def(FinancePermissions.Entries.View, "Entries", "View", "عرض التسويات البسيطة"),
        Def(FinancePermissions.Entries.Create, "Entries", "Create", "تسجيل تسوية بسيطة", impliedBy: FinancePermissions.Entries.View),
        Def(FinancePermissions.Entries.Approve, "Entries", "Approve", "اعتماد التسويات", impliedBy: FinancePermissions.Entries.View),
        Def(FinancePermissions.Entries.Free, "Entries", "Free", "الإعفاء والتسوية الحرة", isDangerous: true, impliedBy: FinancePermissions.Entries.View),

        Def(FinancePermissions.Assets.View, "Assets", "View", "عرض الأصول الثابتة"),
        Def(FinancePermissions.Assets.Manage, "Assets", "Manage", "إدارة الأصول الثابتة", impliedBy: FinancePermissions.Assets.View),
        Def(FinancePermissions.Assets.Dispose, "Assets", "Dispose", "استبعاد أصل", impliedBy: FinancePermissions.Assets.View),
        Def(FinancePermissions.Assets.Depreciate, "Assets", "Depreciate", "تشغيل نقص القيمة الشهري", isDangerous: true, impliedBy: FinancePermissions.Assets.View),

        Def(FinancePermissions.Payroll.View, "Payroll", "View", "عرض ترحيل الرواتب"),
        Def(FinancePermissions.Payroll.Post, "Payroll", "Post", "ترحيل الرواتب", impliedBy: FinancePermissions.Payroll.View),

        // SE-1 (sponsor engine). The catalog goes from 198 to 203.
        Def(FinancePermissions.Programs.View, "Programs", "View", "عرض برامج الكفالة"),
        Def(FinancePermissions.Programs.Manage, "Programs", "Manage", "إدارة برامج الكفالة والكفلاء", impliedBy: FinancePermissions.Programs.View),
        Def(FinancePermissions.Programs.Enroll, "Programs", "Enroll", "إلحاق المستفيدين بالبرامج", impliedBy: FinancePermissions.Programs.View),
        Def(FinancePermissions.Programs.Orders, "Programs", "Orders", "إعداد أوامر الصرف للبرامج", impliedBy: FinancePermissions.Programs.View),
        Def(FinancePermissions.Programs.Approve, "Programs", "Approve", "اعتماد أوامر الصرف للبرامج", isDangerous: true, impliedBy: FinancePermissions.Programs.View),
    ];

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Finance", entity, action, labelAr, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
