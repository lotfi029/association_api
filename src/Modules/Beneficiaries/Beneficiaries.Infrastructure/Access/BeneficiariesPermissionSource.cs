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
    public int ExpectedCount => 20; // RR: + Settings.Manage. + Needs.ViewMoney. NWF: + Needs.Delete. APPROVALS-REMOVED: − the 3 Spn Approve permissions. FC A4: + Export; SPN: + 9 sponsorship-engine permissions

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        .. DeclareBeneficiaries(),
        .. DeclareAttachments(),
        .. DeclareFamilies(),
        .. DeclareSponsorships(),
        // RR: BeneficiariesManager (Hr's RoleCatalog); whoever held Settings.Update got it once (Seed.RolesRedesignV1).
        Spn(BeneficiariesPermissions.Settings.Manage, "Settings", "Manage", "إدارة القوائم الأساسية للمستفيدين", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
    ];

    private static IReadOnlyList<PermissionDefinition> DeclareBeneficiaries() =>
    [
        Def(BeneficiariesPermissions.Beneficiaries.View, "Beneficiaries", "View", "عرض المستفيدين وأفرادهم"),
        Def(BeneficiariesPermissions.Beneficiaries.Create, "Beneficiaries", "Create", "إضافة مستفيد", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Beneficiaries.Update, "Beneficiaries", "Update", "تعديل بيانات المستفيد وأفراده", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Beneficiaries.ChangeStatus, "Beneficiaries", "ChangeStatus", "تغيير حالة المستفيد", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Beneficiaries.Delete, "Beneficiaries", "Delete", "حذف مستفيد غير نشط", isDangerous: true, impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        // NWF D13: deleting a need nothing depends on; Admin only (BS-A4 precedent, Seed.NeedDeleteV1).
        Def(BeneficiariesPermissions.Needs.Delete, "BeneficiaryNeeds", "Delete", "حذف احتياج لا يعتمد عليه مستند", isDangerous: true, impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        // Stands alone on purpose: it must never bring Beneficiaries.View with it.
        new(BeneficiariesPermissions.Needs.ViewMoney, "Beneficiaries", "Needs", "ViewMoney", "عرض الاحتياجات المالية فقط (دون ملفات الأسر)"),
    ];

    // BS-A3: granted by InventoryRoleSeeder's Seed.BeneficiaryAttachmentsV1 to every role holding Beneficiaries.View / .Update.
    private static IReadOnlyList<PermissionDefinition> DeclareAttachments() =>
    [
        Def(BeneficiariesPermissions.Attachments.View, "BeneficiaryAttachments", "View", "عرض مرفقات المستفيد", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Attachments.Manage, "BeneficiaryAttachments", "Manage", "إدارة مرفقات المستفيد", impliedBy: BeneficiariesPermissions.Attachments.View),
    ];

    // RD2 (redesign v2, A5): labels say «المستفيد» for the household, «الفرد» for a person, «العائل» for the head;
    // codes and count unchanged. (FC A1 had «الأسر / المستفيدون».)
    // FAM-A2: granted by InventoryRoleSeeder's Seed.FamiliesV1 to every role holding Beneficiaries.Update.
    // FAM-A6 (D3): only LabelAr text changed in this file («مستفيد» → «الأسرة/الأسر», a beneficiary IS a family since FAM);
    // the permission strings, entity keys and count are unchanged. The catalog sends no entity heading - the web's
    // enum-labels.ts owns those.
    private static IReadOnlyList<PermissionDefinition> DeclareFamilies() =>
    [
        Def(BeneficiariesPermissions.Beneficiaries.Restructure, "Beneficiaries", "Restructure", "إعادة هيكلة المستفيدين (تغيير العائل، النقل، الدمج)", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Beneficiaries.Export, "Beneficiaries", "Export", "تصدير ملف المستفيد", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
        Def(BeneficiariesPermissions.Members.Health, "FamilyMembers", "Health", "عرض وتعديل البيانات الصحية للأفراد", impliedBy: BeneficiariesPermissions.Beneficiaries.View),
    ];

    // SPN: the sponsorship engine. Module "Beneficiaries". Granted by InventoryRoleSeeder's Seed.SponsorEngineV1 (every role
    // holding Inventory.Beneficiaries.Update) and FinanceRoleSeeder's Seed.FinanceRolesV5 (FinanceManager, Accountant).
    private static IReadOnlyList<PermissionDefinition> DeclareSponsorships() =>
    [
        Spn(BeneficiariesPermissions.Sponsorships.View, "Sponsorships", "View", "عرض الكفالات واحتياجات الكفالة"),
        Spn(BeneficiariesPermissions.Sponsorships.Manage, "Sponsorships", "Manage", "إدارة الكفالات والاحتياجات والكفلاء وتفعيلها", impliedBy: BeneficiariesPermissions.Sponsorships.View),
        Spn(BeneficiariesPermissions.Sponsorships.Export, "Sponsorships", "Export", "تصدير كشوف وتقارير الكفالات", impliedBy: BeneficiariesPermissions.Sponsorships.View),
        Spn(BeneficiariesPermissions.Sponsorships.Settings, "Sponsorships", "Settings", "إعدادات الكفالات وأنواع المدد", impliedBy: BeneficiariesPermissions.Sponsorships.View),
        Spn(BeneficiariesPermissions.SponsorPayments.Record, "SponsorPayments", "Record", "تسجيل دفعات الكفلاء وتأكيدها", impliedBy: BeneficiariesPermissions.Sponsorships.View),
        Spn(BeneficiariesPermissions.SponsorOrders.Prepare, "SponsorOrders", "Prepare", "إعداد أوامر صرف الكفالات وتنفيذها وتأكيد التسليم", impliedBy: BeneficiariesPermissions.Sponsorships.View),
        Spn(BeneficiariesPermissions.SponsorOrders.ChargeAssociation, "SponsorOrders", "ChargeAssociation", "صرف باقي أمر الكفالة من أموال الجمعية", isDangerous: true, impliedBy: BeneficiariesPermissions.SponsorOrders.Prepare),
    ];

    private static PermissionDefinition Spn(
        string permission, string entity, string action, string labelAr,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Beneficiaries", entity, action, labelAr, IsDangerous: isDangerous, ImpliedBy: impliedBy);

    private static PermissionDefinition Def(
        string permission, string entity, string action, string labelAr,
        bool isDangerous = false, string? impliedBy = null) =>
        new(permission, "Inventory", entity, action, labelAr, IsDangerous: isDangerous, ImpliedBy: impliedBy);
}
