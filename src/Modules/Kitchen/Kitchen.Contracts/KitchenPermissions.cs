namespace Kitchen.Contracts;

/// <summary>
/// Permission constants the Kitchen module owns, referenced by symbol - never as a bare string
/// (matching every other module's own convention). Plan §4's own 39, plus K0 disagreement 10's
/// <see cref="MaterialReturns"/> group (4, D-KIT-17/18's returns-in-v1 amendment) = 43 total,
/// matched exactly by <c>KitchenPermissionSource.ExpectedCount</c>. Every non-View action is
/// <c>ImpliedBy</c> its own entity's <c>View</c>; <see cref="Kitchens.OperateAll"/> is
/// <c>ImpliedBy</c> <see cref="Kitchens.ViewAll"/>, itself <c>ImpliedBy</c>
/// <see cref="Kitchens.View"/> - the identical two-level chain Inventory's own
/// <c>Warehouses.OperateAll</c>/<c>Stock.ViewAllWarehouses</c> pair established (INV-FIX-1/H2/D2),
/// re-used here for the identical reason (a scope read-grant implying its own write escalation
/// must never be blind to the entity it acts on).
/// </summary>
public static class KitchenPermissions
{
    public static class Kitchens
    {
        public const string View = "Kitchen.Kitchens.View";
        public const string Create = "Kitchen.Kitchens.Create";
        public const string Update = "Kitchen.Kitchens.Update";
        public const string ChangeStatus = "Kitchen.Kitchens.ChangeStatus";
        public const string AssignStaff = "Kitchen.Kitchens.AssignStaff";

        /// <summary>Read-only, mirroring <c>Inventory.Contracts.InventoryPermissions.Stock.ViewAllWarehouses</c>'s
        /// own reasoning exactly - grants visibility across every kitchen, never the right to act
        /// in one the caller isn't staff of.</summary>
        public const string ViewAll = "Kitchen.Kitchens.ViewAll";

        /// <summary>The distinct cross-kitchen WRITE grant, mirroring
        /// <c>InventoryPermissions.Warehouses.OperateAll</c>.</summary>
        public const string OperateAll = "Kitchen.Kitchens.OperateAll";
    }

    public static class Meals
    {
        public const string View = "Kitchen.Meals.View";
        public const string Create = "Kitchen.Meals.Create";
        public const string Update = "Kitchen.Meals.Update";
        public const string ChangeStatus = "Kitchen.Meals.ChangeStatus";
    }

    public static class MaterialRequests
    {
        public const string View = "Kitchen.MaterialRequests.View";
        public const string Create = "Kitchen.MaterialRequests.Create";
        public const string Submit = "Kitchen.MaterialRequests.Submit";
        public const string Cancel = "Kitchen.MaterialRequests.Cancel";

        /// <summary>K0 disagreement 7: an Inventory-staff action, unscoped by kitchen - Inventory
        /// already sees every open request org-wide through <c>IKitchenRequestReader</c>.</summary>
        public const string Reject = "Kitchen.MaterialRequests.Reject";
    }

    public static class Deliveries
    {
        public const string View = "Kitchen.Deliveries.View";
        public const string Receive = "Kitchen.Deliveries.Receive";
    }

    public static class Stock
    {
        public const string View = "Kitchen.Stock.View";
    }

    public static class MaterialWriteOffs
    {
        public const string View = "Kitchen.MaterialWriteOffs.View";
        public const string Create = "Kitchen.MaterialWriteOffs.Create";
        public const string Confirm = "Kitchen.MaterialWriteOffs.Confirm";
    }

    public static class Plans
    {
        public const string View = "Kitchen.Plans.View";
        public const string Create = "Kitchen.Plans.Create";
        public const string Update = "Kitchen.Plans.Update";
        public const string Approve = "Kitchen.Plans.Approve";
    }

    public static class Production
    {
        public const string View = "Kitchen.Production.View";
        public const string Create = "Kitchen.Production.Create";
        public const string Produce = "Kitchen.Production.Produce";
        public const string Cancel = "Kitchen.Production.Cancel";
    }

    public static class MealDistributions
    {
        public const string View = "Kitchen.MealDistributions.View";
        public const string Create = "Kitchen.MealDistributions.Create";
        public const string Confirm = "Kitchen.MealDistributions.Confirm";
        public const string Cancel = "Kitchen.MealDistributions.Cancel";
    }

    public static class MealWaste
    {
        public const string View = "Kitchen.MealWaste.View";
        public const string Create = "Kitchen.MealWaste.Create";
    }

    /// <summary>K0 disagreement 10 (D-KIT-17/18's returns-in-v1 amendment) - not in the plan's own
    /// §4 table, added when returns were pulled into v1.</summary>
    public static class MaterialReturns
    {
        public const string View = "Kitchen.MaterialReturns.View";
        public const string Create = "Kitchen.MaterialReturns.Create";
        public const string Confirm = "Kitchen.MaterialReturns.Confirm";
        public const string Cancel = "Kitchen.MaterialReturns.Cancel";
    }

    public static class Reports
    {
        public const string View = "Kitchen.Reports.View";
        public const string Export = "Kitchen.Reports.Export";
    }

    public static class Dashboard
    {
        public const string View = "Kitchen.Dashboard.View";
    }

    /// <summary>KS-A1 (S7/S8): the kitchen side of a kitchen store (مخزن المطبخ) - read its stock and
    /// documents, and operate it (receipts, counts, issues, receiving transfers/returns) when the
    /// <c>KitchenStoreManagedFrom</c> setting allows the kitchen module. Scoped by the caller's kitchens.</summary>
    public static class Store
    {
        public const string View = "Kitchen.Store.View";
        public const string Operate = "Kitchen.Store.Operate";
    }

    /// <summary>SE-A1 (§2.3): seasons - one kitchen's working period; Manage creates, activates and closes
    /// them (closing deactivates the kitchen). Scoped by the caller's kitchens.</summary>
    public static class Seasons
    {
        public const string View = "Kitchen.Seasons.View";
        public const string Manage = "Kitchen.Seasons.Manage";
    }

    /// <summary>MC-A1 (§6): meal costing - the price list, extras, standard costs, order extras and the cost reports.
    /// Management only: the Cook gets none.</summary>
    public static class Costing
    {
        public const string View = "Kitchen.Costing.View";
        public const string Manage = "Kitchen.Costing.Manage";
    }

    /// <summary>MC (§6): the donation-quote service «خدمة التبرع بالوجبات».</summary>
    public static class DonationQuotes
    {
        public const string View = "Kitchen.DonationQuotes.View";
        public const string Manage = "Kitchen.DonationQuotes.Manage";
    }
}
