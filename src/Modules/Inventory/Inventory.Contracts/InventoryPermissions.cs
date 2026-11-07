namespace Inventory.Contracts;

/// <summary>
/// Permission constants the Inventory module owns, referenced by symbol - never as a bare string
/// (matching `HrPermissions`' own convention). The permission string begins "Inventory." (the
/// module's identifier). `INVENTORY-Functional-Requirements-v1.md` §15 (FR-PER-INV-001) is the
/// source of the original 65 constants across 18 entity groups; INV-FIX-1/H2/D2 added a 66th,
/// <see cref="Warehouses.OperateAll"/>, with no FR precedent - a post-review owner decision, not
/// a functional requirement. Atomic - one action, one permission, no <c>Manage</c>
/// bundles - and every non-View action is <c>ImpliedBy</c> its entity's <c>View</c> (FR-PER-INV-001)
/// so a role granted an action is never blind to the screen it acts on.
/// <para>
/// <b>split-sup-ben Phase 2: none of the nested classes below are declared into the registry
/// from this module anymore</b> (see
/// <see cref="Inventory.Infrastructure.Access.InventoryPermissionSource"/>'s own correction) -
/// <c>Suppliers.Contracts.SuppliersPermissions</c>/<c>Beneficiaries.Contracts.BeneficiariesPermissions</c>
/// now own that. <b>Phase 3</b> deleted the <c>Suppliers</c>/<c>SupplierProducts</c> nested
/// classes outright, once the endpoint/handler files that referenced them moved to the Suppliers
/// module; <b>Phase 4</b> did the same for <c>Beneficiaries</c>/<c>Needs</c>, once their own
/// endpoint/handler files moved to the Beneficiaries module.
/// </para>
/// </summary>
public static class InventoryPermissions
{
    public static class Products
    {
        public const string View = "Inventory.Products.View";
        public const string Create = "Inventory.Products.Create";
        public const string Update = "Inventory.Products.Update";
        public const string ChangeStatus = "Inventory.Products.ChangeStatus";
        public const string SetStockLevel = "Inventory.Products.SetStockLevel";
    }

    public static class Categories
    {
        public const string View = "Inventory.Categories.View";
        public const string Create = "Inventory.Categories.Create";
        public const string Update = "Inventory.Categories.Update";
    }

    public static class Units
    {
        public const string View = "Inventory.Units.View";
        public const string Create = "Inventory.Units.Create";
        public const string Update = "Inventory.Units.Update";
    }

    public static class Warehouses
    {
        public const string View = "Inventory.Warehouses.View";
        public const string Create = "Inventory.Warehouses.Create";
        public const string Update = "Inventory.Warehouses.Update";
        public const string ChangeStatus = "Inventory.Warehouses.ChangeStatus";
        public const string AssignKeeper = "Inventory.Warehouses.AssignKeeper";

        /// <summary>INV-FIX-1/H2/D2. <see cref="Stock.ViewAllWarehouses"/> is read-only by
        /// design - a keeper of warehouse A who is separately granted it to look at other
        /// warehouses' stock must not thereby be able to confirm, dispatch, or otherwise write in
        /// a warehouse they don't keep. This is the distinct cross-warehouse WRITE grant,
        /// <c>ImpliedBy</c> <see cref="Stock.ViewAllWarehouses"/> (so a holder is never blind to
        /// the stock they can act on) and consumed by
        /// <c>WarehouseScopeGuard.EnsureWarehouseWritableAsync</c>, never by the read-only
        /// <c>EnsureWarehouseInScopeAsync</c>/<c>ApplyWarehouseScope</c> gates.</summary>
        public const string OperateAll = "Inventory.Warehouses.OperateAll";
    }

    /// <summary>INV2 (plan §2.7, §4): the one movement document. Granted from the old document permissions by
    /// <c>Seed.InventorySimplifyGrantsV1</c>; the old ones are removed in S6.</summary>
    public static class StockEntries
    {
        public const string View = "Inventory.StockEntries.View";
        public const string Create = "Inventory.StockEntries.Create";
        public const string Submit = "Inventory.StockEntries.Submit";
        public const string Receive = "Inventory.StockEntries.Receive";
        public const string Cancel = "Inventory.StockEntries.Cancel";
        public const string Attach = "Inventory.StockEntries.Attach";
    }

    /// <summary>INV2 (plan §2.6): counts and opening balances (replace adjustments).</summary>
    public static class StockCounts
    {
        public const string View = "Inventory.StockCounts.View";
        public const string Create = "Inventory.StockCounts.Create";
        public const string Submit = "Inventory.StockCounts.Submit";
    }

    public static class Receipts
    {
        public const string View = "Inventory.Receipts.View";
        public const string Create = "Inventory.Receipts.Create";
        public const string Update = "Inventory.Receipts.Update";
        public const string Confirm = "Inventory.Receipts.Confirm";
        public const string Cancel = "Inventory.Receipts.Cancel";
    }

    public static class Distributions
    {
        public const string View = "Inventory.Distributions.View";
        public const string Create = "Inventory.Distributions.Create";
        public const string Update = "Inventory.Distributions.Update";
        public const string Confirm = "Inventory.Distributions.Confirm";
        public const string Cancel = "Inventory.Distributions.Cancel";
        public const string AttachProof = "Inventory.Distributions.AttachProof";
    }

    public static class Returns
    {
        public const string View = "Inventory.Returns.View";
        public const string Create = "Inventory.Returns.Create";
        public const string Confirm = "Inventory.Returns.Confirm";
        public const string Cancel = "Inventory.Returns.Cancel";
    }

    public static class Transfers
    {
        public const string View = "Inventory.Transfers.View";
        public const string Create = "Inventory.Transfers.Create";
        public const string Dispatch = "Inventory.Transfers.Dispatch";
        public const string Receive = "Inventory.Transfers.Receive";
        public const string Cancel = "Inventory.Transfers.Cancel";
    }

    public static class Adjustments
    {
        public const string View = "Inventory.Adjustments.View";
        public const string Create = "Inventory.Adjustments.Create";
        public const string Confirm = "Inventory.Adjustments.Confirm";
    }

    public static class Stock
    {
        public const string View = "Inventory.Stock.View";

        /// <summary>The all-scope permission passed to <c>ApplyWarehouseScope</c> (N2) - the
        /// Inventory analogue of HR's view-all permission in <c>ApplyScope</c>.</summary>
        public const string ViewAllWarehouses = "Inventory.Stock.ViewAllWarehouses";
    }

    public static class Batches
    {
        public const string View = "Inventory.Batches.View";
        public const string OverrideAllocation = "Inventory.Batches.OverrideAllocation";
    }

    public static class Transactions
    {
        public const string View = "Inventory.Transactions.View";
    }

    /// <summary>Kitchen K1 (D-KIT-10) - issuing raw materials to a kitchen. Not a warehouse
    /// transfer (the destination isn't a warehouse), so it is its own document type rather than
    /// reusing <see cref="Transfers"/>.</summary>
    /// <summary>KS-A (P7/P8): purchase orders (quantities only, no prices - D4). Kitchen users reach
    /// kitchen-store purchase orders through <c>Kitchen.Store.View/Operate</c> instead.</summary>
    /// <summary>LR (plan §6): lending of lendable units - units register / maintenance, lending create / handover / period
    /// change / cancel, and returns. Shipped strings, never renamed.</summary>
    public static class Lending
    {
        public const string View = "Inventory.Lending.View";
        public const string Manage = "Inventory.Lending.Manage";
    }

    /// <summary>LR (plan §6, D3): retirement «التكهين» needs an approval by someone other than the requester.</summary>
    public static class Retirement
    {
        public const string Request = "Inventory.Retirement.Request";
        public const string Approve = "Inventory.Retirement.Approve";
    }

    public static class PurchaseOrders
    {
        public const string View = "Inventory.PurchaseOrders.View";
        public const string Manage = "Inventory.PurchaseOrders.Manage";
    }

    public static class KitchenIssues
    {
        public const string View = "Inventory.KitchenIssues.View";
        public const string Create = "Inventory.KitchenIssues.Create";
        public const string Confirm = "Inventory.KitchenIssues.Confirm";
        public const string Cancel = "Inventory.KitchenIssues.Cancel";
    }

    /// <summary>K6b (D-KIT-17/18) - receiving raw materials a kitchen returned.</summary>
    public static class KitchenReturns
    {
        public const string View = "Inventory.KitchenReturns.View";
        public const string Receive = "Inventory.KitchenReturns.Receive";
    }

    public static class Reports
    {
        public const string View = "Inventory.Reports.View";
        public const string Export = "Inventory.Reports.Export";
    }

    public static class Dashboard
    {
        public const string View = "Inventory.Dashboard.View";
    }
}
