using Beneficiaries.Contracts;
using BuildingBlocks.Access;

namespace Beneficiaries.Infrastructure.Access;

/// <summary>
/// split-sup-ben Phase 2/D-SPL-5. Declares the permission strings that used to be declared by
/// <c>Inventory.Infrastructure.Access.InventoryPermissionSource</c>'s own
/// <c>DeclareBeneficiaries</c> method (now removed from there) - byte-
/// identical <c>Permission</c>/<c>LabelAr</c>/<c>LabelEn</c>/<c>IsDangerous</c>/<c>ImpliedBy</c>
/// values (BS-A1: the five <c>Inventory.Needs.*</c> went with the Needs feature). <b><c>Module</c> stays <c>"Inventory"</c></b>, per the plan's own C10 "Already
/// established" note.
/// </summary>
internal sealed class BeneficiariesPermissionSource : IPermissionSource
{
    public int ExpectedCount => 4;

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        .. DeclareBeneficiaries(),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareBeneficiaries() =>
    [
        Def(BeneficiariesPermissions.Beneficiaries.View, "Beneficiaries", "View", "عرض المستفيدين", "View beneficiaries"),
        Def(BeneficiariesPermissions.Beneficiaries.Create, "Beneficiaries", "Create", "إضافة مستفيد", "Add beneficiary", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Beneficiaries.Update, "Beneficiaries", "Update", "تعديل بيانات المستفيد", "Edit beneficiary data", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Beneficiaries.ChangeStatus, "Beneficiaries", "ChangeStatus", "تغيير حالة المستفيد", "Change beneficiary status", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
    ];

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr, string? labelEn = null,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Inventory", entity, action, labelAr, labelEn, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
