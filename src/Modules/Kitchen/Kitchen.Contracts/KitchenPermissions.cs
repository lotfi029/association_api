namespace Kitchen.Contracts;

/// <summary>
/// Permission constants the Kitchen module owns, referenced by symbol - never as a bare string
/// (matching every other module's own convention). Plan §4's own 39, plus K0 disagreement 10's
/// <see cref="MaterialReturns"/> group (4, D-KIT-17/18's returns-in-v1 amendment) = 43, then KS/SE/FIX-5 (49) and KX's
/// <see cref="Extras"/> (4) = 53 total, matched exactly by <c>KitchenPermissionSource.ExpectedCount</c>. Every non-View action is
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

        /// <summary>KV2-K8 (MB-5): pick a batch instead of FEFO at dispatch.</summary>
        public const string OverrideBatch = "Kitchen.MealDistributions.OverrideBatch";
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

    /// <summary>FIX-5: the cost of one meal in a batch. <c>View</c> = see meal cost and batch money (and every money field
    /// in Kitchen reads); <c>Manage</c> = edit (override) a batch's money. Management only: the Cook gets none. (MC-A1's
    /// price list, extras, standard costs and dashboard were removed in FIX-5.)</summary>
    public static class Costing
    {
        public const string View = "Kitchen.Costing.View";
        public const string Manage = "Kitchen.Costing.Manage";
    }

    /// <summary>KX (FR-017, plan §3.8): extra materials on a production order. <c>Create</c>/<c>Cancel</c> = the kitchen
    /// manager (X-D1); <c>Approve</c> (dangerous) = above the limit, organisation-wide (X-D16/C1) - FinanceManager and Admin;
    /// <c>View</c> = everyone working with extras, including the Cook. Every action is implied by <c>View</c>.</summary>
    public static class Extras
    {
        public const string View = "Kitchen.Extras.View";
        public const string Create = "Kitchen.Extras.Create";
        public const string Approve = "Kitchen.Extras.Approve";
        public const string Cancel = "Kitchen.Extras.Cancel";
    }


    /// <summary>KD-3/KD-4: the kitchen's purchase orders. <c>Approve</c> = the kitchen manager's approval of a kitchen-raised
    /// order (before the finance approval); <c>Receive</c> = receive a kitchen purchase order into the kitchen store (the kitchen
    /// manager and the cook). Both are implied by the kitchen store's <c>Stock.View</c>.</summary>
    public static class Purchases
    {
        public const string Approve = "Kitchen.Purchases.Approve";
        public const string Receive = "Kitchen.Purchases.Receive";
    }

    /// <summary>KV2-K4 (BRD MD-1, K6): distribution destinations - a master.</summary>
    public static class Destinations
    {
        public const string View = "Kitchen.Destinations.View";
        public const string Manage = "Kitchen.Destinations.Manage";
    }

    /// <summary>KV2-K9 (BRD §19.4, D8): one delete permission per group, plus the dangerous "with effects" (a delete that cancels an
    /// Inventory document or removes a posted record) and the Admin-only closed-season / season / kitchen deletes.</summary>
    public static class Delete
    {
        public const string Requests = "Kitchen.Requests.Delete";
        public const string Production = "Kitchen.Production.Delete";
        public const string Plans = "Kitchen.Plans.Delete";
        public const string Meals = "Kitchen.Meals.Delete";
        public const string MaterialRequests = "Kitchen.MaterialRequests.Delete";
        public const string MaterialWriteOffs = "Kitchen.MaterialWriteOffs.Delete";
        public const string MaterialReturns = "Kitchen.MaterialReturns.Delete";
        public const string MealDistributions = "Kitchen.MealDistributions.Delete";
        public const string MealWaste = "Kitchen.MealWaste.Delete";
        public const string Extras = "Kitchen.Extras.Delete";
        public const string Masters = "Kitchen.Masters.Delete";
        public const string WithEffects = "Kitchen.Delete.WithEffects";
        public const string ClosedSeason = "Kitchen.Delete.ClosedSeason";
        public const string Season = "Kitchen.Delete.Season";
        public const string Kitchen = "Kitchen.Delete.Kitchen";
    }
}
