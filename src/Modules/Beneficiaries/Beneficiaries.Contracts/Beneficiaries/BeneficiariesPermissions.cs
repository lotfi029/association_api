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
    }

    public static class Needs
    {
        public const string View = "Inventory.Needs.View";
        public const string Create = "Inventory.Needs.Create";
        public const string Update = "Inventory.Needs.Update";
        public const string ChangeStatus = "Inventory.Needs.ChangeStatus";
        public const string Cancel = "Inventory.Needs.Cancel";
    }
}
