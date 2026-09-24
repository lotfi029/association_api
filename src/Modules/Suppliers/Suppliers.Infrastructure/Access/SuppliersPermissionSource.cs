using BuildingBlocks.Access;
using Suppliers.Contracts;

namespace Suppliers.Infrastructure.Access;

/// <summary>
/// split-sup-ben Phase 2/D-SPL-5. Declares the 8 permission strings that used to be declared by
/// <c>Inventory.Infrastructure.Access.InventoryPermissionSource</c>'s own
/// <c>DeclareSuppliers</c>/<c>DeclareSupplierProducts</c> methods (now removed from there) - byte-
/// identical <c>Permission</c>/<c>LabelAr</c>/<c>LabelEn</c>/<c>IsDangerous</c>/<c>ImpliedBy</c>
/// values, so the permission catalog's own JSON is unchanged. <b><c>Module</c> stays
/// <c>"Inventory"</c></b>, per the plan's own C10 "Already established" note - the strings
/// themselves, and the module they group under in the permission UI, do not change; only which
/// project OWNS the C# declaration does.
/// </summary>
internal sealed class SuppliersPermissionSource : IPermissionSource
{
    public int ExpectedCount => 8;

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        .. DeclareSuppliers(),
        .. DeclareSupplierProducts(),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareSuppliers() =>
    [
        Def(SuppliersPermissions.Suppliers.View, "Suppliers", "View", "عرض الموردين والمتبرعين", "View suppliers and donors"),
        Def(SuppliersPermissions.Suppliers.Create, "Suppliers", "Create", "إضافة مورد أو متبرع", "Add supplier or donor", impliedBy: SuppliersPermissions.Suppliers.View),
        Def(SuppliersPermissions.Suppliers.Update, "Suppliers", "Update", "تعديل بيانات المورد", "Edit supplier data", impliedBy: SuppliersPermissions.Suppliers.View),
        Def(SuppliersPermissions.Suppliers.ChangeStatus, "Suppliers", "ChangeStatus", "تغيير حالة المورد", "Change supplier status", impliedBy: SuppliersPermissions.Suppliers.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareSupplierProducts() =>
    [
        Def(SuppliersPermissions.SupplierProducts.View, "SupplierProducts", "View", "عرض أصناف الموردين", "View supplier product catalogue"),
        Def(SuppliersPermissions.SupplierProducts.Link, "SupplierProducts", "Link", "ربط صنف بمورد", "Link product to supplier", impliedBy: SuppliersPermissions.SupplierProducts.View),
        Def(SuppliersPermissions.SupplierProducts.Unlink, "SupplierProducts", "Unlink", "إلغاء ربط صنف بمورد", "Unlink product from supplier", impliedBy: SuppliersPermissions.SupplierProducts.View),
        Def(SuppliersPermissions.SupplierProducts.SetPreferred, "SupplierProducts", "SetPreferred", "تحديد المورد المفضل", "Set preferred supplier", impliedBy: SuppliersPermissions.SupplierProducts.View),
    ];

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr, string? labelEn = null,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Inventory", entity, action, labelAr, labelEn, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
