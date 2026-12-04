namespace Kitchen.Contracts;

/// <summary>
/// Permission constants the Kitchen module owns, referenced by symbol - never as a bare string
/// (matching every other module's own convention). Plan §4's own 39, plus K0 disagreement 10's
/// <see cref="MaterialReturns"/> group (4, D-KIT-17/18's returns-in-v1 amendment) = 43, then KS/SE/FIX-5 (49) and KX's
/// <see cref="Extras"/> (4) = 53 total, matched exactly by <c>KitchenPermissionSource.ExpectedCount</c>. Every non-View action is
/// <c>ImpliedBy</c> its own entity's <c>View</c>. KST (2026-12-03): <c>Kitchens.AssignStaff</c>, <c>Kitchens.ViewAll</c> and
/// <c>Kitchens.OperateAll</c> are gone with kitchen staff - every holder of a kitchen permission works in every kitchen.
/// </summary>
public static class KitchenPermissions
{
    /// <summary>Production without kitchens (2026-12-04): the production settings - the default fund and warehouse a new line
    /// starts with. Replaces the removed <c>Kitchen.Kitchens.*</c> and <c>Kitchen.Seasons.*</c>.</summary>
    public static class Settings
    {
        public const string View = "Kitchen.Settings.View";
        public const string Update = "Kitchen.Settings.Update";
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
        public const string Submit = "Kitchen.MaterialRequests.Submit";
        public const string Cancel = "Kitchen.MaterialRequests.Cancel";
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
        public const string Confirm = "Kitchen.MaterialReturns.Confirm";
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


    /// <summary>KD-4: <c>Receive</c> = receive a kitchen purchase order into the kitchen store (the kitchen manager and the cook),
    /// implied by the kitchen store's <c>Stock.View</c>. KPW removed <c>Kitchen.Purchases.Approve</c> (no kitchen approval step).</summary>
    public static class Purchases
    {
        public const string Receive = "Kitchen.Purchases.Receive";
    }

    /// <summary>KV2-K4 (BRD MD-1, K6): distribution destinations - a master.</summary>
    public static class Destinations
    {
        public const string View = "Kitchen.Destinations.View";
        public const string Manage = "Kitchen.Destinations.Manage";
    }

    /// <summary>KV2-K9 (BRD §19.4, D8): one delete permission per group, production without kitchens: no cascade,
    /// no "with effects" and no season / kitchen deletes - a delete is refused while anything depends on the row.</summary>
    public static class Delete
    {
        public const string Production = "Kitchen.Production.Delete";
        public const string Meals = "Kitchen.Meals.Delete";
        public const string MaterialRequests = "Kitchen.MaterialRequests.Delete";
        public const string MaterialWriteOffs = "Kitchen.MaterialWriteOffs.Delete";
        public const string MaterialReturns = "Kitchen.MaterialReturns.Delete";
        public const string MealDistributions = "Kitchen.MealDistributions.Delete";
        public const string MealWaste = "Kitchen.MealWaste.Delete";
        public const string Extras = "Kitchen.Extras.Delete";
        public const string Masters = "Kitchen.Masters.Delete";
    }
}
