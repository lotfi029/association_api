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
/// <b>split-sup-ben Phase 2: the <see cref="Suppliers"/>/<see cref="SupplierProducts"/>/
/// <see cref="Beneficiaries"/>/<see cref="Needs"/> nested classes below are no longer declared
/// into the registry from this module</b> (see
/// <see cref="Inventory.Infrastructure.Access.InventoryPermissionSource"/>'s own correction) -
/// <c>Suppliers.Contracts.SuppliersPermissions</c>/<c>Beneficiaries.Contracts.BeneficiariesPermissions</c>
/// now own that. Left here, unchanged, purely because the endpoint/handler files that still
/// reference these constants have not moved yet (Phase 3/4's own job) - deleted once nothing in
/// this module references them anymore.
/// </para>
/// </summary>
public static class InventoryPermissions
{
    public static class Beneficiaries
    {
        public const string View = "Inventory.Beneficiaries.View";
        public const string Create = "Inventory.Beneficiaries.Create";
        public const string Update = "Inventory.Beneficiaries.Update";
        public const string ChangeStatus = "Inventory.Beneficiaries.ChangeStatus";
    }

    public static class Needs
    {
        public const string View = "Inventory.Needs.View";
        public const string Create = "Inventory.Needs.Create";
        public const string Update = "Inventory.Needs.Update";
        public const string ChangeStatus = "Inventory.Needs.ChangeStatus";
        public const string Cancel = "Inventory.Needs.Cancel";
    }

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

    public static class Suppliers
    {
        public const string View = "Inventory.Suppliers.View";
        public const string Create = "Inventory.Suppliers.Create";
        public const string Update = "Inventory.Suppliers.Update";
        public const string ChangeStatus = "Inventory.Suppliers.ChangeStatus";
    }

    public static class SupplierProducts
    {
        public const string View = "Inventory.SupplierProducts.View";
        public const string Link = "Inventory.SupplierProducts.Link";
        public const string Unlink = "Inventory.SupplierProducts.Unlink";
        public const string SetPreferred = "Inventory.SupplierProducts.SetPreferred";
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
        public const string OverrideEntitlement = "Inventory.Distributions.OverrideEntitlement";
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
