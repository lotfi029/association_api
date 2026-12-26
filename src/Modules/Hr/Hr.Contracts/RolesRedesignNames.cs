namespace Hr.Contracts;

/// <summary>RR: the four roles the redesign added, beside <see cref="SystemRoleNames"/>, <see cref="InventoryRoleNames"/>,
/// <see cref="FinanceRoleNames"/> and <see cref="KitchenRoleNames"/>. Created once by <c>Seed.RolesRedesignV1</c>.</summary>
public static class RolesRedesignNames
{
    public const string Auditor = "Auditor";
    public const string BeneficiaryOfficer = "BeneficiaryOfficer";
    public const string BeneficiariesManager = "BeneficiariesManager";
    public const string SponsorshipOfficer = "SponsorshipOfficer";
}

/// <summary>RR: the area a default role belongs to, as <c>GET /api/roles</c> sends it. The web owns the Arabic headings.</summary>
public static class RoleAreas
{
    public const string System = "System";
    public const string Oversight = "Oversight";
    public const string Beneficiaries = "Beneficiaries";
    public const string Sponsorships = "Sponsorships";
    public const string Inventory = "Inventory";
    public const string Finance = "Finance";
    public const string Kitchen = "Kitchen";
}
