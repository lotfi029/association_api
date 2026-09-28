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
    public int ExpectedCount => 57;

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        .. DeclareProducts(),
        .. DeclareCategories(),
        .. DeclareUnits(),
        .. DeclareWarehouses(),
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
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareProducts() =>
    [
        Def(InventoryPermissions.Products.View, "Products", "View", "عرض الأصناف", "View products"),
        Def(InventoryPermissions.Products.Create, "Products", "Create", "إضافة صنف", "Add product", impliedBy: InventoryPermissions.Products.View),
        Def(InventoryPermissions.Products.Update, "Products", "Update", "تعديل بيانات الصنف", "Edit product data", impliedBy: InventoryPermissions.Products.View),
        Def(InventoryPermissions.Products.ChangeStatus, "Products", "ChangeStatus", "تغيير حالة الصنف", "Change product status", impliedBy: InventoryPermissions.Products.View),
        Def(InventoryPermissions.Products.SetStockLevel, "Products", "SetStockLevel", "تحديد الحد الأدنى للمخزون", "Set minimum stock level", impliedBy: InventoryPermissions.Products.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareCategories() =>
    [
        Def(InventoryPermissions.Categories.View, "Categories", "View", "عرض فئات الأصناف", "View product categories"),
        Def(InventoryPermissions.Categories.Create, "Categories", "Create", "إضافة فئة", "Add category", impliedBy: InventoryPermissions.Categories.View),
        Def(InventoryPermissions.Categories.Update, "Categories", "Update", "تعديل الفئة", "Edit category", impliedBy: InventoryPermissions.Categories.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareUnits() =>
    [
        Def(InventoryPermissions.Units.View, "Units", "View", "عرض وحدات القياس", "View units of measure"),
        Def(InventoryPermissions.Units.Create, "Units", "Create", "إضافة وحدة قياس", "Add unit of measure", impliedBy: InventoryPermissions.Units.View),
        Def(InventoryPermissions.Units.Update, "Units", "Update", "تعديل وحدة القياس", "Edit unit of measure", impliedBy: InventoryPermissions.Units.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareWarehouses() =>
    [
        Def(InventoryPermissions.Warehouses.View, "Warehouses", "View", "عرض المخازن", "View warehouses"),
        Def(InventoryPermissions.Warehouses.Create, "Warehouses", "Create", "إضافة مخزن", "Add warehouse", impliedBy: InventoryPermissions.Warehouses.View),
        Def(InventoryPermissions.Warehouses.Update, "Warehouses", "Update", "تعديل بيانات المخزن", "Edit warehouse data", impliedBy: InventoryPermissions.Warehouses.View),
        Def(InventoryPermissions.Warehouses.ChangeStatus, "Warehouses", "ChangeStatus", "تغيير حالة المخزن", "Change warehouse status", impliedBy: InventoryPermissions.Warehouses.View),
        Def(InventoryPermissions.Warehouses.AssignKeeper, "Warehouses", "AssignKeeper", "تعيين أمين المخزن", "Assign warehouse keeper", isDangerous: true, impliedBy: InventoryPermissions.Warehouses.View),
        Def(InventoryPermissions.Warehouses.OperateAll, "Warehouses", "OperateAll", "العمل في جميع المخازن", "Act (write) in every warehouse", isDangerous: true, impliedBy: InventoryPermissions.Stock.ViewAllWarehouses),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareReceipts() =>
    [
        Def(InventoryPermissions.Receipts.View, "Receipts", "View", "عرض عمليات الاستلام", "View receipts"),
        Def(InventoryPermissions.Receipts.Create, "Receipts", "Create", "إنشاء إذن استلام", "Create receipt", impliedBy: InventoryPermissions.Receipts.View),
        Def(InventoryPermissions.Receipts.Update, "Receipts", "Update", "تعديل إذن الاستلام", "Edit receipt", impliedBy: InventoryPermissions.Receipts.View),
        Def(InventoryPermissions.Receipts.Confirm, "Receipts", "Confirm", "اعتماد إذن الاستلام", "Confirm receipt", impliedBy: InventoryPermissions.Receipts.View),
        Def(InventoryPermissions.Receipts.Cancel, "Receipts", "Cancel", "إلغاء إذن الاستلام المعتمد", "Cancel confirmed receipt", isDangerous: true, impliedBy: InventoryPermissions.Receipts.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareDistributions() =>
    [
        Def(InventoryPermissions.Distributions.View, "Distributions", "View", "عرض عمليات الصرف", "View distributions"),
        Def(InventoryPermissions.Distributions.Create, "Distributions", "Create", "إنشاء إذن صرف", "Create distribution", impliedBy: InventoryPermissions.Distributions.View),
        Def(InventoryPermissions.Distributions.Update, "Distributions", "Update", "تعديل إذن الصرف", "Edit distribution", impliedBy: InventoryPermissions.Distributions.View),
        Def(InventoryPermissions.Distributions.Confirm, "Distributions", "Confirm", "اعتماد إذن الصرف", "Confirm distribution", impliedBy: InventoryPermissions.Distributions.View),
        Def(InventoryPermissions.Distributions.Cancel, "Distributions", "Cancel", "إلغاء إذن الصرف المعتمد", "Cancel confirmed distribution", isDangerous: true, impliedBy: InventoryPermissions.Distributions.View),
        Def(InventoryPermissions.Distributions.OverrideEntitlement, "Distributions", "OverrideEntitlement", "تجاوز حد الاستحقاق", "Override entitlement limit", isDangerous: true, impliedBy: InventoryPermissions.Distributions.View),
        Def(InventoryPermissions.Distributions.AttachProof, "Distributions", "AttachProof", "إرفاق إثبات الاستلام", "Attach proof of receipt", impliedBy: InventoryPermissions.Distributions.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareReturns() =>
    [
        Def(InventoryPermissions.Returns.View, "Returns", "View", "عرض المرتجعات", "View returns"),
        Def(InventoryPermissions.Returns.Create, "Returns", "Create", "إنشاء إذن مرتجع", "Create return", impliedBy: InventoryPermissions.Returns.View),
        Def(InventoryPermissions.Returns.Confirm, "Returns", "Confirm", "اعتماد إذن المرتجع", "Confirm return", impliedBy: InventoryPermissions.Returns.View),
        Def(InventoryPermissions.Returns.Cancel, "Returns", "Cancel", "إلغاء إذن المرتجع المعتمد", "Cancel confirmed return", isDangerous: true, impliedBy: InventoryPermissions.Returns.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareTransfers() =>
    [
        Def(InventoryPermissions.Transfers.View, "Transfers", "View", "عرض التحويلات", "View transfers"),
        Def(InventoryPermissions.Transfers.Create, "Transfers", "Create", "إنشاء طلب تحويل", "Create transfer", impliedBy: InventoryPermissions.Transfers.View),
        Def(InventoryPermissions.Transfers.Dispatch, "Transfers", "Dispatch", "شحن التحويل", "Dispatch transfer", impliedBy: InventoryPermissions.Transfers.View),
        Def(InventoryPermissions.Transfers.Receive, "Transfers", "Receive", "استلام التحويل", "Receive transfer", impliedBy: InventoryPermissions.Transfers.View),
        Def(InventoryPermissions.Transfers.Cancel, "Transfers", "Cancel", "إلغاء التحويل", "Cancel transfer", isDangerous: true, impliedBy: InventoryPermissions.Transfers.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareAdjustments() =>
    [
        Def(InventoryPermissions.Adjustments.View, "Adjustments", "View", "عرض التسويات", "View adjustments"),
        Def(InventoryPermissions.Adjustments.Create, "Adjustments", "Create", "إنشاء تسوية مخزون", "Create stock adjustment", impliedBy: InventoryPermissions.Adjustments.View),
        Def(InventoryPermissions.Adjustments.Confirm, "Adjustments", "Confirm", "اعتماد تسوية المخزون", "Confirm stock adjustment", isDangerous: true, impliedBy: InventoryPermissions.Adjustments.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareStock() =>
    [
        Def(InventoryPermissions.Stock.View, "Stock", "View", "عرض الرصيد الحالي", "View current stock"),
        Def(InventoryPermissions.Stock.ViewAllWarehouses, "Stock", "ViewAllWarehouses", "عرض رصيد جميع المخازن", "View stock across all warehouses", impliedBy: InventoryPermissions.Stock.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareBatches() =>
    [
        Def(InventoryPermissions.Batches.View, "Batches", "View", "عرض الدفعات", "View batches"),
        Def(InventoryPermissions.Batches.OverrideAllocation, "Batches", "OverrideAllocation", "تجاوز التخصيص التلقائي للدفعات", "Override automatic batch allocation", isDangerous: true, impliedBy: InventoryPermissions.Batches.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareTransactions() =>
    [
        Def(InventoryPermissions.Transactions.View, "Transactions", "View", "عرض حركات المخزون", "View stock transactions"),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareKitchenIssues() =>
    [
        Def(InventoryPermissions.KitchenIssues.View, "KitchenIssues", "View", "عرض توريدات المطابخ", "View kitchen issues"),
        Def(InventoryPermissions.KitchenIssues.Create, "KitchenIssues", "Create", "إنشاء توريد لمطبخ", "Create kitchen issue", impliedBy: InventoryPermissions.KitchenIssues.View),
        Def(InventoryPermissions.KitchenIssues.Confirm, "KitchenIssues", "Confirm", "اعتماد توريد المطبخ", "Confirm kitchen issue", impliedBy: InventoryPermissions.KitchenIssues.View),
        Def(InventoryPermissions.KitchenIssues.Cancel, "KitchenIssues", "Cancel", "إلغاء توريد المطبخ", "Cancel kitchen issue", isDangerous: true, impliedBy: InventoryPermissions.KitchenIssues.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclarePurchaseOrders() =>
    [
        Def(InventoryPermissions.PurchaseOrders.View, "PurchaseOrders", "View", "عرض أوامر الشراء", "View purchase orders"),
        Def(InventoryPermissions.PurchaseOrders.Manage, "PurchaseOrders", "Manage", "إدارة أوامر الشراء", "Manage purchase orders", impliedBy: InventoryPermissions.PurchaseOrders.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareKitchenReturns() =>
    [
        Def(InventoryPermissions.KitchenReturns.View, "KitchenReturns", "View", "عرض مرتجعات المطابخ", "View kitchen returns"),
        Def(InventoryPermissions.KitchenReturns.Receive, "KitchenReturns", "Receive", "استلام مرتجع المطبخ", "Receive kitchen return", impliedBy: InventoryPermissions.KitchenReturns.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareReports() =>
    [
        Def(InventoryPermissions.Reports.View, "Reports", "View", "عرض التقارير", "View reports"),
        Def(InventoryPermissions.Reports.Export, "Reports", "Export", "تصدير التقارير", "Export reports", impliedBy: InventoryPermissions.Reports.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareDashboard() =>
    [
        Def(InventoryPermissions.Dashboard.View, "Dashboard", "View", "عرض لوحة معلومات المخزون", "View inventory dashboard"),
    ];

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr, string? labelEn = null,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Inventory", entity, action, labelAr, labelEn, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
