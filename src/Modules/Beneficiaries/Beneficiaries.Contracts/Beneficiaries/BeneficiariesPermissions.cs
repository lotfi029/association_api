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

        /// <summary>FAM-A2 (plan §6): change the head, move or split members, merge families. Seeded to every role
        /// holding <see cref="Update"/> (InventoryRoleSeeder's <c>Seed.FamiliesV1</c>).</summary>
        public const string Restructure = "Inventory.Beneficiaries.Restructure";

        /// <summary>FC A4 (plan §6): export a family's dossier or case-study form (PDF/DOCX). The only new permission of
        /// the families run; seeded once to every role holding <see cref="Update"/> (InventoryRoleSeeder's
        /// <c>Seed.FamilyExportV1</c>) - Admin through the registry. Health sections still need <see cref="Members.Health"/>.</summary>
        public const string Export = "Inventory.Beneficiaries.Export";
    }

    /// <summary>FAM-A2 (plan §6): a family member's health data is sensitive - <c>HealthStatusId</c>,
    /// <c>HasDisability</c> and <c>HealthNotes</c> are read and written only with this; without it they are absent from
    /// every response and ignored on write. Seeded like <see cref="Beneficiaries.Restructure"/>.</summary>
    public static class Members
    {
        public const string Health = "Inventory.Beneficiaries.Members.Health";
    }

    /// <summary>NWF (D13): delete a need nothing in another module points at (a recorded BR-007 exception, needs only - Q5).
    /// Dangerous; Admin only (BS-A4 precedent; FIX-5 keeps the frozen role lists unchanged).</summary>
    public static class Needs
    {
        public const string Delete = "Inventory.Beneficiaries.Needs.Delete";

        /// <summary>Read money needs only - no family file, no stock need, no attachment - and, with
        /// Finance.Transactions.Create, make their expense. For Finance staff, who don't hold <see cref="Beneficiaries.View"/>
        /// (which already covers it). Health-sensitive needs still need <see cref="Members.Health"/>. Seeded once to Accountant
        /// and FinanceManager (FinanceRoleSeeder's <c>Seed.FinanceRolesV8</c>).</summary>
        public const string ViewMoney = "Beneficiaries.Needs.ViewMoney";
    }

    /// <summary>BS-A3: a beneficiary's documents and photos (decision 4: the <c>Inventory.</c> prefix, like the rest).</summary>
    public static class Attachments
    {
        public const string View = "Inventory.Beneficiaries.Attachments.View";
        public const string Manage = "Inventory.Beneficiaries.Attachments.Manage";
    }

    /// <summary>SPN (the sponsorship engine, «الكفالات»): needs a sponsor carries, sponsorships and batches, payments and
    /// disbursement orders. Prefix <c>Beneficiaries.</c>, module <c>Beneficiaries</c> (a new area, not a moved one).</summary>
    public static class Sponsorships
    {
        public const string View = "Beneficiaries.Sponsorships.View";
        public const string Manage = "Beneficiaries.Sponsorships.Manage";
        public const string Export = "Beneficiaries.Sponsorships.Export";
        public const string Settings = "Beneficiaries.Sponsorships.Settings";
    }

    /// <summary>RR (RR-D2): the beneficiary lists under «إعدادات الوحدة» - address, case types, priorities, member and income
    /// lists, the needs tree, document types. Split from the app-wide <c>Settings.View</c>/<c>Settings.Update</c>, so whoever
    /// manages the lists can't change the letterhead or the password policy.</summary>
    public static class Settings
    {
        public const string Manage = "Beneficiaries.Settings.Manage";
    }

    public static class SponsorPayments
    {
        public const string Record = "Beneficiaries.SponsorPayments.Record";
    }

    public static class SponsorOrders
    {
        public const string Prepare = "Beneficiaries.SponsorOrders.Prepare";

        /// <summary>PTY decision 12: execute a cash order whose sponsors are short by paying the rest from the association's
        /// money in the same fund. Dangerous.</summary>
        public const string ChargeAssociation = "Beneficiaries.SponsorOrders.ChargeAssociation";
    }
}
