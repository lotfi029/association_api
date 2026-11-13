using BuildingBlocks.Access;
using Inventory.Contracts;

namespace Inventory.Infrastructure.Access;

/// <summary>
/// Declares every permission the Inventory module owns (N0.4, FR-PER-INV-001; 66 as of
/// INV-FIX-1/D2) - ported from WBF's own <c>InventoryPermissionSource.cs</c>. <c>IsDangerous</c>
/// exactly per FR §15's markers; every non-View action carries <c>ImpliedBy</c> pointing at its
/// own entity's <c>View</c>, per FR-PER-INV-001's own rule, with no exceptions. A shipped
/// permission string can be obsoleted but never renamed.
/// <para>
/// <b>Correction, split-sup-ben Phase 2:</b> now declares 49, not 66 - the 17 <c>Suppliers</c>
/// (4), <c>SupplierProducts</c> (4), <c>Beneficiaries</c> (4) and <c>Needs</c> (5) permissions
/// moved out to <c>Suppliers.Infrastructure.Access.SuppliersPermissionSource</c> and
/// <c>Beneficiaries.Infrastructure.Access.BeneficiariesPermissionSource</c> - same strings, same
/// <c>Module: "Inventory"</c>, only the declaring class changed (D-SPL-5). The corresponding
/// nested classes in <see cref="InventoryPermissions"/> are left in place, unused by this file,
/// until Phase 3/4 physically moves the code that still references them.
/// </para>
/// <para>
/// Registered as <c>IPermissionSource</c> in <c>InventoryModule.Register</c> - this repo's
/// aggregating <see cref="PermissionRegistry"/> collects every DI-registered source, unlike WBF's
/// own reflection-based <c>AssemblyScanner.FindImplementations&lt;IPermissionSource&gt;()</c>
/// discovery (see <c>IPermissionSource</c>'s own doc comment for why that shape wasn't ported).
/// </para>
/// </summary>
internal sealed class InventoryPermissionSource : IPermissionSource
{
    /// <summary>INV2-S6: the old document permissions (Receipts, Distributions, Returns, Transfers, Adjustments, KitchenIssues,
    /// KitchenReturns - 29) are gone; StockEntries/StockCounts (S2) replace them.</summary>
    public int ExpectedCount => 49; // INV3 P3: + OpeningBalances.* (4), Adjustments.Approve, Receipts.OverReceive. P2: + ItemAttributes.* (INV2-S6: 40)

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        .. DeclareProducts(),
        .. DeclareCategories(),
        .. DeclareUnits(),
        .. DeclareItemAttributes(),
        .. DeclareDocuments(),
        .. DeclareWarehouses(),
        .. DeclareStockEntries(),
        .. DeclareStock(),
        .. DeclareBatches(),
        .. DeclareTransactions(),
        .. DeclareReports(),
        .. DeclareDashboard(),
        .. DeclarePurchaseOrders(),
        .. DeclareLending(),
    ];

    /// <summary>LR (plan §6): the four lending / retirement permissions (56 → 60).</summary>
    private static IReadOnlyList<PermissionDefinition> DeclareLending() =>
    [
        Def(InventoryPermissions.Lending.View, "Lending", "View", "عرض الإعارات والأجهزة"),
        Def(InventoryPermissions.Lending.Manage, "Lending", "Manage", "إدارة الإعارات والأجهزة", impliedBy: InventoryPermissions.Lending.View),
        Def(InventoryPermissions.Retirement.Request, "Retirement", "Request", "طلب تكهين", impliedBy: InventoryPermissions.Lending.View),
        Def(InventoryPermissions.Retirement.Approve, "Retirement", "Approve", "اعتماد التكهين", isDangerous: true, impliedBy: InventoryPermissions.Retirement.Request),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareProducts() =>
    [
        Def(InventoryPermissions.Products.View, "Products", "View", "عرض الأصناف"),
        Def(InventoryPermissions.Products.Create, "Products", "Create", "إضافة صنف", impliedBy: InventoryPermissions.Products.View),
        Def(InventoryPermissions.Products.Update, "Products", "Update", "تعديل بيانات الصنف", impliedBy: InventoryPermissions.Products.View),
        Def(InventoryPermissions.Products.ChangeStatus, "Products", "ChangeStatus", "تغيير حالة الصنف", impliedBy: InventoryPermissions.Products.View),
        Def(InventoryPermissions.Products.SetStockLevel, "Products", "SetStockLevel", "تحديد الحد الأدنى للمخزون", impliedBy: InventoryPermissions.Products.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareCategories() =>
    [
        Def(InventoryPermissions.Categories.View, "Categories", "View", "عرض فئات الأصناف"),
        Def(InventoryPermissions.Categories.Create, "Categories", "Create", "إضافة فئة", impliedBy: InventoryPermissions.Categories.View),
        Def(InventoryPermissions.Categories.Update, "Categories", "Update", "تعديل الفئة", impliedBy: InventoryPermissions.Categories.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareDocuments() =>
    [
        Def(InventoryPermissions.OpeningBalances.View, "OpeningBalances", "View", "عرض أرصدة أول المدة"),
        Def(InventoryPermissions.OpeningBalances.Create, "OpeningBalances", "Create", "إنشاء رصيد أول المدة", impliedBy: InventoryPermissions.OpeningBalances.View),
        Def(InventoryPermissions.OpeningBalances.Submit, "OpeningBalances", "Submit", "اعتماد رصيد أول المدة", isDangerous: true, impliedBy: InventoryPermissions.OpeningBalances.View),
        Def(InventoryPermissions.OpeningBalances.Cancel, "OpeningBalances", "Cancel", "إلغاء رصيد أول المدة", isDangerous: true, impliedBy: InventoryPermissions.OpeningBalances.View),
        Def(InventoryPermissions.Adjustments.Approve, "Adjustments", "Approve", "اعتماد تسوية فوق حد الموافقة", isDangerous: true, impliedBy: InventoryPermissions.StockCounts.Submit),
        Def(InventoryPermissions.Receipts.OverReceive, "Receipts", "OverReceive", "استلام أكثر من المتبقي في أمر الشراء", isDangerous: true, impliedBy: InventoryPermissions.StockEntries.Submit),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareItemAttributes() =>
    [
        Def(InventoryPermissions.ItemAttributes.View, "ItemAttributes", "View", "عرض سمات الأصناف"),
        Def(InventoryPermissions.ItemAttributes.Create, "ItemAttributes", "Create", "إضافة سمة أو قيمة", impliedBy: InventoryPermissions.ItemAttributes.View),
        Def(InventoryPermissions.ItemAttributes.Update, "ItemAttributes", "Update", "تعديل سمة أو قيمة", impliedBy: InventoryPermissions.ItemAttributes.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareUnits() =>
    [
        Def(InventoryPermissions.Units.View, "Units", "View", "عرض وحدات القياس"),
        Def(InventoryPermissions.Units.Create, "Units", "Create", "إضافة وحدة قياس", impliedBy: InventoryPermissions.Units.View),
        Def(InventoryPermissions.Units.Update, "Units", "Update", "تعديل وحدة القياس", impliedBy: InventoryPermissions.Units.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareWarehouses() =>
    [
        Def(InventoryPermissions.Warehouses.View, "Warehouses", "View", "عرض المخازن"),
        Def(InventoryPermissions.Warehouses.Create, "Warehouses", "Create", "إضافة مخزن", impliedBy: InventoryPermissions.Warehouses.View),
        Def(InventoryPermissions.Warehouses.Update, "Warehouses", "Update", "تعديل بيانات المخزن", impliedBy: InventoryPermissions.Warehouses.View),
        Def(InventoryPermissions.Warehouses.ChangeStatus, "Warehouses", "ChangeStatus", "تغيير حالة المخزن", impliedBy: InventoryPermissions.Warehouses.View),
        Def(InventoryPermissions.Warehouses.AssignKeeper, "Warehouses", "AssignKeeper", "تعيين أمين المخزن", isDangerous: true, impliedBy: InventoryPermissions.Warehouses.View),
        Def(InventoryPermissions.Warehouses.OperateAll, "Warehouses", "OperateAll", "العمل في جميع المخازن", isDangerous: true, impliedBy: InventoryPermissions.Stock.ViewAllWarehouses),
    ];

    // INV2 §4: the unified movement document and the count. Submit, Receive and Cancel move stock, so Cancel is dangerous
    // like every old document's cancel.
    private static IReadOnlyList<PermissionDefinition> DeclareStockEntries() =>
    [
        Def(InventoryPermissions.StockEntries.View, "StockEntries", "View", "عرض حركات المخزون"),
        Def(InventoryPermissions.StockEntries.Create, "StockEntries", "Create", "إنشاء وتعديل مسودة حركة مخزون", impliedBy: InventoryPermissions.StockEntries.View),
        Def(InventoryPermissions.StockEntries.Submit, "StockEntries", "Submit", "ترحيل حركة المخزون", impliedBy: InventoryPermissions.StockEntries.View),
        Def(InventoryPermissions.StockEntries.Receive, "StockEntries", "Receive", "استلام تحويل أو مرتجع مطبخ", impliedBy: InventoryPermissions.StockEntries.View),
        Def(InventoryPermissions.StockEntries.Cancel, "StockEntries", "Cancel", "إلغاء حركة مخزون مرحّلة", isDangerous: true, impliedBy: InventoryPermissions.StockEntries.View),
        Def(InventoryPermissions.StockEntries.Attach, "StockEntries", "Attach", "إرفاق ملفات بحركة المخزون", impliedBy: InventoryPermissions.StockEntries.View),
        Def(InventoryPermissions.StockCounts.View, "StockCounts", "View", "عرض الجرد"),
        Def(InventoryPermissions.StockCounts.Create, "StockCounts", "Create", "إنشاء وتعديل الجرد", impliedBy: InventoryPermissions.StockCounts.View),
        Def(InventoryPermissions.StockCounts.Submit, "StockCounts", "Submit", "ترحيل الجرد", isDangerous: true, impliedBy: InventoryPermissions.StockCounts.View),
    ];






    private static IReadOnlyList<PermissionDefinition> DeclareStock() =>
    [
        Def(InventoryPermissions.Stock.View, "Stock", "View", "عرض الرصيد الحالي"),
        Def(InventoryPermissions.Stock.ViewAllWarehouses, "Stock", "ViewAllWarehouses", "عرض رصيد جميع المخازن", impliedBy: InventoryPermissions.Stock.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareBatches() =>
    [
        Def(InventoryPermissions.Batches.View, "Batches", "View", "عرض الدفعات"),
        Def(InventoryPermissions.Batches.OverrideAllocation, "Batches", "OverrideAllocation", "تجاوز التخصيص التلقائي للدفعات", isDangerous: true, impliedBy: InventoryPermissions.Batches.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareTransactions() =>
    [
        Def(InventoryPermissions.Transactions.View, "Transactions", "View", "عرض حركات المخزون"),
    ];


    private static IReadOnlyList<PermissionDefinition> DeclarePurchaseOrders() =>
    [
        Def(InventoryPermissions.PurchaseOrders.View, "PurchaseOrders", "View", "عرض أوامر الشراء"),
        Def(InventoryPermissions.PurchaseOrders.Manage, "PurchaseOrders", "Manage", "إدارة أوامر الشراء", impliedBy: InventoryPermissions.PurchaseOrders.View),
    ];


    private static IReadOnlyList<PermissionDefinition> DeclareReports() =>
    [
        Def(InventoryPermissions.Reports.View, "Reports", "View", "عرض التقارير"),
        Def(InventoryPermissions.Reports.Export, "Reports", "Export", "تصدير التقارير", impliedBy: InventoryPermissions.Reports.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareDashboard() =>
    [
        Def(InventoryPermissions.Dashboard.View, "Dashboard", "View", "عرض لوحة معلومات المخزون"),
    ];

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Inventory", entity, action, labelAr, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
