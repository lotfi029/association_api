using Beneficiaries.Contracts;
using BuildingBlocks.Access;

namespace Beneficiaries.Infrastructure.Access;

/// <summary>
/// split-sup-ben Phase 2/D-SPL-5. Declares the permission strings that used to be declared by
/// <c>Inventory.Infrastructure.Access.InventoryPermissionSource</c>'s own
/// <c>DeclareBeneficiaries</c> method (now removed from there) - byte-
/// identical <c>Permission</c>/<c>LabelAr</c>/<c>IsDangerous</c>/<c>ImpliedBy</c>
/// values (BS-A1: the five <c>Inventory.Needs.*</c> went with the Needs feature). <b><c>Module</c> stays <c>"Inventory"</c></b>, per the plan's own C10 "Already
/// established" note.
/// </summary>
internal sealed class BeneficiariesPermissionSource : IPermissionSource
{
    public int ExpectedCount => 10; // FC A4: + Export

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        .. DeclareBeneficiaries(),
        .. DeclareAttachments(),
        .. DeclareFamilies(),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareBeneficiaries() =>
    [
        Def(BeneficiariesPermissions.Beneficiaries.View, "Beneficiaries", "View", "عرض الأسر والمستفيدين"),
        Def(BeneficiariesPermissions.Beneficiaries.Create, "Beneficiaries", "Create", "إضافة أسرة", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Beneficiaries.Update, "Beneficiaries", "Update", "تعديل بيانات الأسرة والمستفيدين", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Beneficiaries.ChangeStatus, "Beneficiaries", "ChangeStatus", "تغيير حالة الأسرة", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Beneficiaries.Delete, "Beneficiaries", "Delete", "حذف أسرة غير نشطة", isDangerous: true, impliedBy: BeneficiariesPermissions.Beneficiaries.View),
    ];

    // BS-A3: granted by InventoryRoleSeeder's Seed.BeneficiaryAttachmentsV1 to every role holding Beneficiaries.View / .Update.
    private static IReadOnlyList<PermissionDefinition> DeclareAttachments() =>
    [
        Def(BeneficiariesPermissions.Attachments.View, "BeneficiaryAttachments", "View", "عرض مرفقات الأسرة", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Attachments.Manage, "BeneficiaryAttachments", "Manage", "إدارة مرفقات الأسرة", impliedBy: BeneficiariesPermissions.Attachments.View),
    ];

    // FC A1: labels say «الأسر / المستفيدون» (a family = الأسرة, a person = المستفيد); codes and count unchanged.
    // FAM-A2: granted by InventoryRoleSeeder's Seed.FamiliesV1 to every role holding Beneficiaries.Update.
    // FAM-A6 (D3): only LabelAr text changed in this file («مستفيد» → «الأسرة/الأسر», a beneficiary IS a family since FAM);
    // the permission strings, entity keys and count are unchanged. The catalog sends no entity heading - the web's
    // enum-labels.ts owns those.
    private static IReadOnlyList<PermissionDefinition> DeclareFamilies() =>
    [
        Def(BeneficiariesPermissions.Beneficiaries.Restructure, "Beneficiaries", "Restructure", "إعادة هيكلة الأسر (تغيير رب الأسرة، النقل، الدمج)", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Beneficiaries.Export, "Beneficiaries", "Export", "تصدير ملف الأسرة", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Members.Health, "FamilyMembers", "Health", "عرض وتعديل البيانات الصحية للمستفيدين", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
    ];

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Inventory", entity, action, labelAr, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
