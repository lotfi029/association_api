namespace Beneficiaries.Contracts;

/// <summary>
/// split-sup-ben Phase 2/D-SPL-5. Permission constants Beneficiaries now owns, referenced by
/// symbol - never as a bare string. The strings themselves are UNCHANGED from Inventory's own
/// original declarations (still prefixed <c>Inventory.</c>, still declared with
/// <c>Module: "Inventory"</c> - see <see cref="Access.BeneficiariesPermissionSource"/>'s own doc
/// comment) - only which C# class declares them into the aggregated registry has moved.
/// </summary>
public static class BeneficiariesPermissions
{
    public static class Beneficiaries
    {
        public const string View = "Inventory.Beneficiaries.View";
        public const string Create = "Inventory.Beneficiaries.Create";
        public const string Update = "Inventory.Beneficiaries.Update";
        public const string ChangeStatus = "Inventory.Beneficiaries.ChangeStatus";

        /// <summary>BS-A4: delete an inactive, unlinked beneficiary. Dangerous; Admin only (InventoryRoleSeeder's
        /// <c>Seed.BeneficiaryDeleteV1</c> keeps it off InventoryManager).</summary>
        public const string Delete = "Inventory.Beneficiaries.Delete";
    }

    /// <summary>BS-A3: a beneficiary's documents and photos (decision 4: the <c>Inventory.</c> prefix, like the rest).</summary>
    public static class Attachments
    {
        public const string View = "Inventory.Beneficiaries.Attachments.View";
        public const string Manage = "Inventory.Beneficiaries.Attachments.Manage";
    }
}
