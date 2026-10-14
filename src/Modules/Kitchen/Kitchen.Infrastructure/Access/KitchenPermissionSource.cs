using BuildingBlocks.Access;
using Kitchen.Contracts;

namespace Kitchen.Infrastructure.Access;

/// <summary>Declares every permission the Kitchen module owns - plan §4 plus K0 disagreement 10's
/// <c>MaterialReturns</c> group (D-KIT-17/18) = 43; with KS/SE/FIX-5 49, and KX's <c>Extras</c> (4) 53. <c>Module: "Kitchen"</c> throughout. Every
/// non-View action is <c>ImpliedBy</c> its own entity's <c>View</c>, no exceptions - matching
/// Inventory's own FR-PER-INV-001 rule, applied here as this module's own convention since there
/// is no WBF source to cite.</summary>
internal sealed class KitchenPermissionSource : IPermissionSource
{
    public int ExpectedCount => 53;

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        .. DeclareKitchens(),
        .. DeclareMeals(),
        .. DeclareMaterialRequests(),
        .. DeclareDeliveries(),
        .. DeclareStock(),
        .. DeclareMaterialWriteOffs(),
        .. DeclarePlans(),
        .. DeclareProduction(),
        .. DeclareMealDistributions(),
        .. DeclareMealWaste(),
        .. DeclareMaterialReturns(),
        .. DeclareReports(),
        .. DeclareDashboard(),
        .. DeclareStore(),
        .. DeclareSeasons(),
        .. DeclareCosting(),
        .. DeclareExtras(),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareKitchens() =>
    [
        Def(KitchenPermissions.Kitchens.View, "Kitchens", "View", "عرض المطابخ", "View kitchens"),
        Def(KitchenPermissions.Kitchens.Create, "Kitchens", "Create", "إضافة مطبخ", "Add kitchen", impliedBy: KitchenPermissions.Kitchens.View),
        Def(KitchenPermissions.Kitchens.Update, "Kitchens", "Update", "تعديل بيانات المطبخ", "Edit kitchen data", impliedBy: KitchenPermissions.Kitchens.View),
        Def(KitchenPermissions.Kitchens.ChangeStatus, "Kitchens", "ChangeStatus", "تغيير حالة المطبخ", "Change kitchen status", impliedBy: KitchenPermissions.Kitchens.View),
        Def(KitchenPermissions.Kitchens.AssignStaff, "Kitchens", "AssignStaff", "تعيين طاقم المطبخ", "Assign kitchen staff", isDangerous: true, impliedBy: KitchenPermissions.Kitchens.View),
        Def(KitchenPermissions.Kitchens.ViewAll, "Kitchens", "ViewAll", "عرض جميع المطابخ", "View every kitchen", isDangerous: true, impliedBy: KitchenPermissions.Kitchens.View),
        Def(KitchenPermissions.Kitchens.OperateAll, "Kitchens", "OperateAll", "العمل في جميع المطابخ", "Act (write) in every kitchen", isDangerous: true, impliedBy: KitchenPermissions.Kitchens.ViewAll),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMeals() =>
    [
        Def(KitchenPermissions.Meals.View, "Meals", "View", "عرض الوجبات والوصفات", "View meals and recipes"),
        Def(KitchenPermissions.Meals.Create, "Meals", "Create", "إضافة وجبة", "Add meal", impliedBy: KitchenPermissions.Meals.View),
        Def(KitchenPermissions.Meals.Update, "Meals", "Update", "تعديل الوجبة والوصفة", "Edit meal and recipe", impliedBy: KitchenPermissions.Meals.View),
        Def(KitchenPermissions.Meals.ChangeStatus, "Meals", "ChangeStatus", "تغيير حالة الوجبة", "Change meal status", impliedBy: KitchenPermissions.Meals.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMaterialRequests() =>
    [
        Def(KitchenPermissions.MaterialRequests.View, "MaterialRequests", "View", "عرض طلبات المواد", "View material requests"),
        Def(KitchenPermissions.MaterialRequests.Create, "MaterialRequests", "Create", "إنشاء طلب مواد", "Create material request", impliedBy: KitchenPermissions.MaterialRequests.View),
        Def(KitchenPermissions.MaterialRequests.Submit, "MaterialRequests", "Submit", "تقديم طلب المواد", "Submit material request", impliedBy: KitchenPermissions.MaterialRequests.View),
        Def(KitchenPermissions.MaterialRequests.Cancel, "MaterialRequests", "Cancel", "إلغاء طلب المواد", "Cancel material request", isDangerous: true, impliedBy: KitchenPermissions.MaterialRequests.View),
        Def(KitchenPermissions.MaterialRequests.Reject, "MaterialRequests", "Reject", "رفض طلب المواد", "Reject material request", isDangerous: true, impliedBy: KitchenPermissions.MaterialRequests.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareDeliveries() =>
    [
        Def(KitchenPermissions.Deliveries.View, "Deliveries", "View", "عرض توريدات المطبخ", "View kitchen deliveries"),
        Def(KitchenPermissions.Deliveries.Receive, "Deliveries", "Receive", "استلام توريد المطبخ", "Receive kitchen delivery", impliedBy: KitchenPermissions.Deliveries.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareStock() =>
    [
        Def(KitchenPermissions.Stock.View, "Stock", "View", "عرض مخزون المطبخ", "View kitchen stock"),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMaterialWriteOffs() =>
    [
        Def(KitchenPermissions.MaterialWriteOffs.View, "MaterialWriteOffs", "View", "عرض إهلاك المواد", "View material write-offs"),
        Def(KitchenPermissions.MaterialWriteOffs.Create, "MaterialWriteOffs", "Create", "إنشاء إهلاك مواد", "Create material write-off", impliedBy: KitchenPermissions.MaterialWriteOffs.View),
        Def(KitchenPermissions.MaterialWriteOffs.Confirm, "MaterialWriteOffs", "Confirm", "اعتماد إهلاك المواد", "Confirm material write-off", isDangerous: true, impliedBy: KitchenPermissions.MaterialWriteOffs.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclarePlans() =>
    [
        Def(KitchenPermissions.Plans.View, "Plans", "View", "عرض خطط الإنتاج", "View production plans"),
        Def(KitchenPermissions.Plans.Create, "Plans", "Create", "إنشاء خطة إنتاج", "Create production plan", impliedBy: KitchenPermissions.Plans.View),
        Def(KitchenPermissions.Plans.Update, "Plans", "Update", "تعديل خطة الإنتاج", "Edit production plan", impliedBy: KitchenPermissions.Plans.View),
        Def(KitchenPermissions.Plans.Approve, "Plans", "Approve", "اعتماد خطة الإنتاج", "Approve production plan", isDangerous: true, impliedBy: KitchenPermissions.Plans.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareProduction() =>
    [
        Def(KitchenPermissions.Production.View, "Production", "View", "عرض أوامر الإنتاج", "View production orders"),
        Def(KitchenPermissions.Production.Create, "Production", "Create", "إنشاء أمر إنتاج", "Create production order", impliedBy: KitchenPermissions.Production.View),
        Def(KitchenPermissions.Production.Produce, "Production", "Produce", "تنفيذ الإنتاج", "Produce (cook) order", isDangerous: true, impliedBy: KitchenPermissions.Production.View),
        Def(KitchenPermissions.Production.Cancel, "Production", "Cancel", "إلغاء أمر الإنتاج", "Cancel production order", impliedBy: KitchenPermissions.Production.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMealDistributions() =>
    [
        Def(KitchenPermissions.MealDistributions.View, "MealDistributions", "View", "عرض توزيعات الوجبات", "View meal distributions"),
        Def(KitchenPermissions.MealDistributions.Create, "MealDistributions", "Create", "إنشاء توزيع وجبات", "Create meal distribution", impliedBy: KitchenPermissions.MealDistributions.View),
        Def(KitchenPermissions.MealDistributions.Confirm, "MealDistributions", "Confirm", "اعتماد توزيع الوجبات", "Confirm meal distribution", impliedBy: KitchenPermissions.MealDistributions.View),
        Def(KitchenPermissions.MealDistributions.Cancel, "MealDistributions", "Cancel", "إلغاء توزيع الوجبات", "Cancel meal distribution", impliedBy: KitchenPermissions.MealDistributions.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMealWaste() =>
    [
        Def(KitchenPermissions.MealWaste.View, "MealWaste", "View", "عرض هدر الوجبات", "View meal waste"),
        Def(KitchenPermissions.MealWaste.Create, "MealWaste", "Create", "تسجيل هدر وجبات", "Record meal waste", impliedBy: KitchenPermissions.MealWaste.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMaterialReturns() =>
    [
        Def(KitchenPermissions.MaterialReturns.View, "MaterialReturns", "View", "عرض مرتجعات المواد للمخازن", "View material returns to inventory"),
        Def(KitchenPermissions.MaterialReturns.Create, "MaterialReturns", "Create", "إنشاء مرتجع مواد", "Create material return", impliedBy: KitchenPermissions.MaterialReturns.View),
        Def(KitchenPermissions.MaterialReturns.Confirm, "MaterialReturns", "Confirm", "اعتماد مرتجع المواد", "Confirm material return", impliedBy: KitchenPermissions.MaterialReturns.View),
        Def(KitchenPermissions.MaterialReturns.Cancel, "MaterialReturns", "Cancel", "إلغاء مرتجع المواد", "Cancel material return", impliedBy: KitchenPermissions.MaterialReturns.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareReports() =>
    [
        Def(KitchenPermissions.Reports.View, "Reports", "View", "عرض تقارير المطبخ", "View kitchen reports"),
        Def(KitchenPermissions.Reports.Export, "Reports", "Export", "تصدير تقارير المطبخ", "Export kitchen reports", impliedBy: KitchenPermissions.Reports.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareDashboard() =>
    [
        Def(KitchenPermissions.Dashboard.View, "Dashboard", "View", "عرض لوحة معلومات المطبخ", "View kitchen dashboard"),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareStore() =>
    [
        Def(KitchenPermissions.Store.View, "Store", "View", "عرض مخزن المطبخ", "View kitchen store"),
        Def(KitchenPermissions.Store.Operate, "Store", "Operate", "إدارة مخزن المطبخ", "Operate kitchen store", impliedBy: KitchenPermissions.Store.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareSeasons() =>
    [
        Def(KitchenPermissions.Seasons.View, "Seasons", "View", "عرض المواسم", "View seasons"),
        Def(KitchenPermissions.Seasons.Manage, "Seasons", "Manage", "إدارة المواسم", "Manage seasons", isDangerous: true, impliedBy: KitchenPermissions.Seasons.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareCosting() =>
    [
        // FIX-5: the donation-quote pair is removed; Costing now means "the cost of one meal in a batch".
        Def(KitchenPermissions.Costing.View, "Costing", "View", "عرض تكلفة الوجبات", "View meal cost"),
        Def(KitchenPermissions.Costing.Manage, "Costing", "Manage", "تعديل تكلفة الدفعة", "Edit batch money", impliedBy: KitchenPermissions.Costing.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareExtras() =>
    [
        Def(KitchenPermissions.Extras.View, "Extras", "View", "عرض المواد الإضافية", "View extra materials"),
        Def(KitchenPermissions.Extras.Create, "Extras", "Create", "طلب مادة إضافية", "Request extra materials", impliedBy: KitchenPermissions.Extras.View),
        Def(KitchenPermissions.Extras.Approve, "Extras", "Approve", "اعتماد المواد الإضافية فوق الحد", "Approve extra materials above the limit",
            isDangerous: true, impliedBy: KitchenPermissions.Extras.View),
        Def(KitchenPermissions.Extras.Cancel, "Extras", "Cancel", "إلغاء أو تخفيض مادة إضافية", "Cancel or reduce extra materials", impliedBy: KitchenPermissions.Extras.View),
    ];

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr, string? labelEn = null,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Kitchen", entity, action, labelAr, labelEn, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
