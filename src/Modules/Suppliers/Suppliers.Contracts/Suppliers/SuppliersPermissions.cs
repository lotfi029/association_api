namespace Suppliers.Contracts;

/// <summary>
/// split-sup-ben Phase 2/D-SPL-5. Permission constants Suppliers now owns, referenced by symbol -
/// never as a bare string. The strings themselves are UNCHANGED from Inventory's own original
/// declarations (still prefixed <c>Inventory.</c>, still declared with <c>Module: "Inventory"</c> -
/// see <see cref="Access.SuppliersPermissionSource"/>'s own doc comment) - only which C# class
/// declares them into the aggregated registry has moved. A shipped permission string can be
/// obsoleted but never renamed (the Inventory plan's own rule, carried over unchanged).
/// </summary>
public static class SuppliersPermissions
{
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
}
