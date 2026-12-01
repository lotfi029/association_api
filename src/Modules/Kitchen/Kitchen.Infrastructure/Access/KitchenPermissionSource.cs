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
    public int ExpectedCount => 73; // KD-3: + Purchases.Approve/Receive. // KV2-K4: + Destinations.View/Manage; KV2-K8: + MealDistributions.OverrideBatch; KV2-K9: + 15 deletes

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
        .. DeclareDestinations(),
        .. DeclarePurchases(),
        .. DeclareDeletes(),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareKitchens() =>
    [
        Def(KitchenPermissions.Kitchens.View, "Kitchens", "View", "عرض المطابخ"),
        Def(KitchenPermissions.Kitchens.Create, "Kitchens", "Create", "إضافة مطبخ", impliedBy: KitchenPermissions.Kitchens.View),
        Def(KitchenPermissions.Kitchens.Update, "Kitchens", "Update", "تعديل بيانات المطبخ", impliedBy: KitchenPermissions.Kitchens.View),
        Def(KitchenPermissions.Kitchens.ChangeStatus, "Kitchens", "ChangeStatus", "تغيير حالة المطبخ", impliedBy: KitchenPermissions.Kitchens.View),
        Def(KitchenPermissions.Kitchens.AssignStaff, "Kitchens", "AssignStaff", "تعيين طاقم المطبخ", isDangerous: true, impliedBy: KitchenPermissions.Kitchens.View),
        Def(KitchenPermissions.Kitchens.ViewAll, "Kitchens", "ViewAll", "عرض جميع المطابخ", isDangerous: true, impliedBy: KitchenPermissions.Kitchens.View),
        Def(KitchenPermissions.Kitchens.OperateAll, "Kitchens", "OperateAll", "العمل في جميع المطابخ", isDangerous: true, impliedBy: KitchenPermissions.Kitchens.ViewAll),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMeals() =>
    [
        Def(KitchenPermissions.Meals.View, "Meals", "View", "عرض الوجبات والوصفات"),
        Def(KitchenPermissions.Meals.Create, "Meals", "Create", "إضافة وجبة", impliedBy: KitchenPermissions.Meals.View),
        Def(KitchenPermissions.Meals.Update, "Meals", "Update", "تعديل الوجبة والوصفة", impliedBy: KitchenPermissions.Meals.View),
        Def(KitchenPermissions.Meals.ChangeStatus, "Meals", "ChangeStatus", "تغيير حالة الوجبة", impliedBy: KitchenPermissions.Meals.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMaterialRequests() =>
    [
        Def(KitchenPermissions.MaterialRequests.View, "MaterialRequests", "View", "عرض طلبات المواد"),
        Def(KitchenPermissions.MaterialRequests.Create, "MaterialRequests", "Create", "إنشاء طلب مواد", impliedBy: KitchenPermissions.MaterialRequests.View),
        Def(KitchenPermissions.MaterialRequests.Submit, "MaterialRequests", "Submit", "تقديم طلب المواد", impliedBy: KitchenPermissions.MaterialRequests.View),
        Def(KitchenPermissions.MaterialRequests.Cancel, "MaterialRequests", "Cancel", "إلغاء طلب المواد", isDangerous: true, impliedBy: KitchenPermissions.MaterialRequests.View),
        Def(KitchenPermissions.MaterialRequests.Reject, "MaterialRequests", "Reject", "رفض طلب المواد", isDangerous: true, impliedBy: KitchenPermissions.MaterialRequests.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareDeliveries() =>
    [
        Def(KitchenPermissions.Deliveries.View, "Deliveries", "View", "عرض توريدات المطبخ"),
        Def(KitchenPermissions.Deliveries.Receive, "Deliveries", "Receive", "استلام توريد المطبخ", impliedBy: KitchenPermissions.Deliveries.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareStock() =>
    [
        Def(KitchenPermissions.Stock.View, "Stock", "View", "عرض مخزون المطبخ"),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMaterialWriteOffs() =>
    [
        Def(KitchenPermissions.MaterialWriteOffs.View, "MaterialWriteOffs", "View", "عرض إهلاك المواد"),
        Def(KitchenPermissions.MaterialWriteOffs.Create, "MaterialWriteOffs", "Create", "إنشاء إهلاك مواد", impliedBy: KitchenPermissions.MaterialWriteOffs.View),
        Def(KitchenPermissions.MaterialWriteOffs.Confirm, "MaterialWriteOffs", "Confirm", "اعتماد إهلاك المواد", isDangerous: true, impliedBy: KitchenPermissions.MaterialWriteOffs.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclarePlans() =>
    [
        Def(KitchenPermissions.Plans.View, "Plans", "View", "عرض خطط الإنتاج"),
        Def(KitchenPermissions.Plans.Create, "Plans", "Create", "إنشاء خطة إنتاج", impliedBy: KitchenPermissions.Plans.View),
        Def(KitchenPermissions.Plans.Update, "Plans", "Update", "تعديل خطة الإنتاج", impliedBy: KitchenPermissions.Plans.View),
        Def(KitchenPermissions.Plans.Approve, "Plans", "Approve", "اعتماد خطة الإنتاج", isDangerous: true, impliedBy: KitchenPermissions.Plans.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareProduction() =>
    [
        Def(KitchenPermissions.Production.View, "Production", "View", "عرض أوامر الإنتاج"),
        Def(KitchenPermissions.Production.Create, "Production", "Create", "إنشاء أمر إنتاج", impliedBy: KitchenPermissions.Production.View),
        Def(KitchenPermissions.Production.Produce, "Production", "Produce", "تنفيذ الإنتاج", isDangerous: true, impliedBy: KitchenPermissions.Production.View),
        Def(KitchenPermissions.Production.Cancel, "Production", "Cancel", "إلغاء أمر الإنتاج", impliedBy: KitchenPermissions.Production.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMealDistributions() =>
    [
        Def(KitchenPermissions.MealDistributions.View, "MealDistributions", "View", "عرض توزيعات الوجبات"),
        Def(KitchenPermissions.MealDistributions.Create, "MealDistributions", "Create", "إنشاء توزيع وجبات", impliedBy: KitchenPermissions.MealDistributions.View),
        Def(KitchenPermissions.MealDistributions.Confirm, "MealDistributions", "Confirm", "اعتماد توزيع الوجبات", impliedBy: KitchenPermissions.MealDistributions.View),
        Def(KitchenPermissions.MealDistributions.Cancel, "MealDistributions", "Cancel", "إلغاء توزيع الوجبات", impliedBy: KitchenPermissions.MealDistributions.View),
        Def(KitchenPermissions.MealDistributions.OverrideBatch, "MealDistributions", "OverrideBatch", "اختيار دفعة غير الأقرب انتهاءً عند الصرف",
            impliedBy: KitchenPermissions.MealDistributions.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMealWaste() =>
    [
        Def(KitchenPermissions.MealWaste.View, "MealWaste", "View", "عرض هدر الوجبات"),
        Def(KitchenPermissions.MealWaste.Create, "MealWaste", "Create", "تسجيل هدر وجبات", impliedBy: KitchenPermissions.MealWaste.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareMaterialReturns() =>
    [
        Def(KitchenPermissions.MaterialReturns.View, "MaterialReturns", "View", "عرض مرتجعات المواد للمخازن"),
        Def(KitchenPermissions.MaterialReturns.Create, "MaterialReturns", "Create", "إنشاء مرتجع مواد", impliedBy: KitchenPermissions.MaterialReturns.View),
        Def(KitchenPermissions.MaterialReturns.Confirm, "MaterialReturns", "Confirm", "اعتماد مرتجع المواد", impliedBy: KitchenPermissions.MaterialReturns.View),
        Def(KitchenPermissions.MaterialReturns.Cancel, "MaterialReturns", "Cancel", "إلغاء مرتجع المواد", impliedBy: KitchenPermissions.MaterialReturns.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareReports() =>
    [
        Def(KitchenPermissions.Reports.View, "Reports", "View", "عرض تقارير المطبخ"),
        Def(KitchenPermissions.Reports.Export, "Reports", "Export", "تصدير تقارير المطبخ", impliedBy: KitchenPermissions.Reports.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareDashboard() =>
    [
        Def(KitchenPermissions.Dashboard.View, "Dashboard", "View", "عرض لوحة معلومات المطبخ"),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareStore() =>
    [
        Def(KitchenPermissions.Store.View, "Store", "View", "عرض مخزن المطبخ"),
        Def(KitchenPermissions.Store.Operate, "Store", "Operate", "إدارة مخزن المطبخ", impliedBy: KitchenPermissions.Store.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareSeasons() =>
    [
        Def(KitchenPermissions.Seasons.View, "Seasons", "View", "عرض المواسم"),
        Def(KitchenPermissions.Seasons.Manage, "Seasons", "Manage", "إدارة المواسم", isDangerous: true, impliedBy: KitchenPermissions.Seasons.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareCosting() =>
    [
        // FIX-5: the donation-quote pair is removed; Costing now means "the cost of one meal in a batch".
        Def(KitchenPermissions.Costing.View, "Costing", "View", "عرض تكلفة الوجبات"),
        Def(KitchenPermissions.Costing.Manage, "Costing", "Manage", "تعديل تكلفة الدفعة", impliedBy: KitchenPermissions.Costing.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareExtras() =>
    [
        Def(KitchenPermissions.Extras.View, "Extras", "View", "عرض المواد الإضافية"),
        Def(KitchenPermissions.Extras.Create, "Extras", "Create", "طلب مادة إضافية", impliedBy: KitchenPermissions.Extras.View),
        Def(KitchenPermissions.Extras.Approve, "Extras", "Approve", "اعتماد المواد الإضافية فوق الحد",
            isDangerous: true, impliedBy: KitchenPermissions.Extras.View),
        Def(KitchenPermissions.Extras.Cancel, "Extras", "Cancel", "إلغاء أو تخفيض مادة إضافية", impliedBy: KitchenPermissions.Extras.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareDestinations() =>
    [
        Def(KitchenPermissions.Destinations.View, "Destinations", "View", "عرض جهات التوزيع"),
        Def(KitchenPermissions.Destinations.Manage, "Destinations", "Manage", "إدارة جهات التوزيع", impliedBy: KitchenPermissions.Destinations.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclarePurchases() =>
    [
        Def(KitchenPermissions.Purchases.Approve, "Purchases", "Approve", "اعتماد المطبخ لأمر الشراء", impliedBy: KitchenPermissions.Stock.View),
        Def(KitchenPermissions.Purchases.Receive, "Purchases", "Receive", "استلام أمر الشراء في مخزن المطبخ", impliedBy: KitchenPermissions.Stock.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareDeletes() =>
    [
        Def(KitchenPermissions.Delete.Requests, "Requests", "Delete", "حذف طلبات الإنتاج"),
        Def(KitchenPermissions.Delete.Production, "Production", "Delete", "حذف بنود وتشغيلات الإنتاج"),
        Def(KitchenPermissions.Delete.Plans, "Plans", "Delete", "حذف الخطط"),
        Def(KitchenPermissions.Delete.Meals, "Meals", "Delete", "حذف الوجبات والوصفات والتصنيفات"),
        Def(KitchenPermissions.Delete.MaterialRequests, "MaterialRequests", "Delete", "حذف طلبات المواد"),
        Def(KitchenPermissions.Delete.MaterialWriteOffs, "MaterialWriteOffs", "Delete", "حذف شطب المواد"),
        Def(KitchenPermissions.Delete.MaterialReturns, "MaterialReturns", "Delete", "حذف مرتجعات المطبخ"),
        Def(KitchenPermissions.Delete.MealDistributions, "MealDistributions", "Delete", "حذف توزيعات الوجبات"),
        Def(KitchenPermissions.Delete.MealWaste, "MealWaste", "Delete", "حذف دفعات وهالك الوجبات"),
        Def(KitchenPermissions.Delete.Extras, "Extras", "Delete", "حذف المواد الإضافية"),
        Def(KitchenPermissions.Delete.Masters, "Masters", "Delete", "حذف جهات التوزيع ورعاة الموسم"),
        Def(KitchenPermissions.Delete.WithEffects, "Delete", "WithEffects", "حذف مع إلغاء مستندات المخزون أو سجلات مُرحّلة", isDangerous: true),
        Def(KitchenPermissions.Delete.ClosedSeason, "Delete", "ClosedSeason", "الحذف في موسم مغلق", isDangerous: true),
        Def(KitchenPermissions.Delete.Season, "Delete", "Season", "حذف موسم بكل محتواه", isDangerous: true),
        Def(KitchenPermissions.Delete.Kitchen, "Delete", "Kitchen", "حذف مطبخ بكل محتواه", isDangerous: true),
    ];

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Kitchen", entity, action, labelAr, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
