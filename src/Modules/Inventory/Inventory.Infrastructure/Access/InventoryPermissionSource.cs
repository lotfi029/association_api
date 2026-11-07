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
    /// <summary>Kitchen K1: 49 (split-sup-ben's own count) + 4 (<see cref="InventoryPermissions.KitchenIssues"/>)
    /// + 2 (<see cref="InventoryPermissions.KitchenReturns"/>) = 55.</summary>
    public int ExpectedCount => 69;

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        .. DeclareProducts(),
        .. DeclareCategories(),
        .. DeclareUnits(),
        .. DeclareWarehouses(),
        .. DeclareStockEntries(),
        .. DeclareReceipts(),
        .. DeclareDistributions(),
        .. DeclareReturns(),
        .. DeclareTransfers(),
        .. DeclareAdjustments(),
        .. DeclareStock(),
        .. DeclareBatches(),
        .. DeclareTransactions(),
        .. DeclareKitchenIssues(),
        .. DeclareKitchenReturns(),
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

    private static IReadOnlyList<PermissionDefinition> DeclareReceipts() =>
    [
        Def(InventoryPermissions.Receipts.View, "Receipts", "View", "عرض عمليات الاستلام"),
        Def(InventoryPermissions.Receipts.Create, "Receipts", "Create", "إنشاء إذن استلام", impliedBy: InventoryPermissions.Receipts.View),
        Def(InventoryPermissions.Receipts.Update, "Receipts", "Update", "تعديل إذن الاستلام", impliedBy: InventoryPermissions.Receipts.View),
        Def(InventoryPermissions.Receipts.Confirm, "Receipts", "Confirm", "اعتماد إذن الاستلام", impliedBy: InventoryPermissions.Receipts.View),
        Def(InventoryPermissions.Receipts.Cancel, "Receipts", "Cancel", "إلغاء إذن الاستلام المعتمد", isDangerous: true, impliedBy: InventoryPermissions.Receipts.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareDistributions() =>
    [
        Def(InventoryPermissions.Distributions.View, "Distributions", "View", "عرض عمليات الصرف"),
        Def(InventoryPermissions.Distributions.Create, "Distributions", "Create", "إنشاء إذن صرف", impliedBy: InventoryPermissions.Distributions.View),
        Def(InventoryPermissions.Distributions.Update, "Distributions", "Update", "تعديل إذن الصرف", impliedBy: InventoryPermissions.Distributions.View),
        Def(InventoryPermissions.Distributions.Confirm, "Distributions", "Confirm", "اعتماد إذن الصرف", impliedBy: InventoryPermissions.Distributions.View),
        Def(InventoryPermissions.Distributions.Cancel, "Distributions", "Cancel", "إلغاء إذن الصرف المعتمد", isDangerous: true, impliedBy: InventoryPermissions.Distributions.View),
        Def(InventoryPermissions.Distributions.AttachProof, "Distributions", "AttachProof", "إرفاق إثبات الاستلام", impliedBy: InventoryPermissions.Distributions.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareReturns() =>
    [
        Def(InventoryPermissions.Returns.View, "Returns", "View", "عرض المرتجعات"),
        Def(InventoryPermissions.Returns.Create, "Returns", "Create", "إنشاء إذن مرتجع", impliedBy: InventoryPermissions.Returns.View),
        Def(InventoryPermissions.Returns.Confirm, "Returns", "Confirm", "اعتماد إذن المرتجع", impliedBy: InventoryPermissions.Returns.View),
        Def(InventoryPermissions.Returns.Cancel, "Returns", "Cancel", "إلغاء إذن المرتجع المعتمد", isDangerous: true, impliedBy: InventoryPermissions.Returns.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareTransfers() =>
    [
        Def(InventoryPermissions.Transfers.View, "Transfers", "View", "عرض التحويلات"),
        Def(InventoryPermissions.Transfers.Create, "Transfers", "Create", "إنشاء طلب تحويل", impliedBy: InventoryPermissions.Transfers.View),
        Def(InventoryPermissions.Transfers.Dispatch, "Transfers", "Dispatch", "شحن التحويل", impliedBy: InventoryPermissions.Transfers.View),
        Def(InventoryPermissions.Transfers.Receive, "Transfers", "Receive", "استلام التحويل", impliedBy: InventoryPermissions.Transfers.View),
        Def(InventoryPermissions.Transfers.Cancel, "Transfers", "Cancel", "إلغاء التحويل", isDangerous: true, impliedBy: InventoryPermissions.Transfers.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareAdjustments() =>
    [
        Def(InventoryPermissions.Adjustments.View, "Adjustments", "View", "عرض التسويات"),
        Def(InventoryPermissions.Adjustments.Create, "Adjustments", "Create", "إنشاء تسوية مخزون", impliedBy: InventoryPermissions.Adjustments.View),
        Def(InventoryPermissions.Adjustments.Confirm, "Adjustments", "Confirm", "اعتماد تسوية المخزون", isDangerous: true, impliedBy: InventoryPermissions.Adjustments.View),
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

    private static IReadOnlyList<PermissionDefinition> DeclareKitchenIssues() =>
    [
        Def(InventoryPermissions.KitchenIssues.View, "KitchenIssues", "View", "عرض توريدات المطابخ"),
        Def(InventoryPermissions.KitchenIssues.Create, "KitchenIssues", "Create", "إنشاء توريد لمطبخ", impliedBy: InventoryPermissions.KitchenIssues.View),
        Def(InventoryPermissions.KitchenIssues.Confirm, "KitchenIssues", "Confirm", "اعتماد توريد المطبخ", impliedBy: InventoryPermissions.KitchenIssues.View),
        Def(InventoryPermissions.KitchenIssues.Cancel, "KitchenIssues", "Cancel", "إلغاء توريد المطبخ", isDangerous: true, impliedBy: InventoryPermissions.KitchenIssues.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclarePurchaseOrders() =>
    [
        Def(InventoryPermissions.PurchaseOrders.View, "PurchaseOrders", "View", "عرض أوامر الشراء"),
        Def(InventoryPermissions.PurchaseOrders.Manage, "PurchaseOrders", "Manage", "إدارة أوامر الشراء", impliedBy: InventoryPermissions.PurchaseOrders.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareKitchenReturns() =>
    [
        Def(InventoryPermissions.KitchenReturns.View, "KitchenReturns", "View", "عرض مرتجعات المطابخ"),
        Def(InventoryPermissions.KitchenReturns.Receive, "KitchenReturns", "Receive", "استلام مرتجع المطبخ", impliedBy: InventoryPermissions.KitchenReturns.View),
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
