namespace Finance.Contracts;

/// <summary>
/// The Finance module's permission constants (plan §4) - 39 (23 + rev. 2's 16), matched exactly by
/// <c>FinancePermissionSource.ExpectedCount</c>. Referenced by symbol, never as a bare string (the seeded Accountant list
/// in <c>Hr.Infrastructure.Seeding.FinanceRoleSeeder</c> is the one documented exception, since Hr cannot reference
/// <c>Finance.Contracts</c>). Every non-View action is <c>ImpliedBy</c> its group's View. Dangerous: <see cref="Funds.AllFunds"/>
/// (it bypasses fund scope, D-FIN-19) and, rev. 2, <see cref="Loans.WriteOff"/>, <see cref="Entries.Free"/> and
/// <see cref="Assets.Depreciate"/>.
/// </summary>
public static class FinancePermissions
{
    public static class Funds
    {
        public const string View = "Finance.Funds.View";
        public const string Manage = "Finance.Funds.Manage";
        public const string AssignAccess = "Finance.Funds.AssignAccess";

        /// <summary>D-FIN-19: see and operate every fund, with no <c>FundAccess</c> row. Out-of-scope is 404, never 403.</summary>
        public const string AllFunds = "Finance.Funds.AllFunds";
    }

    public static class Accounts
    {
        public const string View = "Finance.Accounts.View";
        public const string Manage = "Finance.Accounts.Manage";
    }

    public static class Categories
    {
        public const string View = "Finance.Categories.View";
        public const string Manage = "Finance.Categories.Manage";
    }

    public static class Transactions
    {
        public const string View = "Finance.Transactions.View";

        /// <summary>Create and edit own drafts (and any system-generated draft).</summary>
        public const string Create = "Finance.Transactions.Create";

        public const string Submit = "Finance.Transactions.Submit";

        /// <summary>Approve and reject.</summary>
        public const string Approve = "Finance.Transactions.Approve";

        public const string Cancel = "Finance.Transactions.Cancel";
        public const string Reverse = "Finance.Transactions.Reverse";
    }

    public static class Sponsorships
    {
        public const string View = "Finance.Sponsorships.View";
        public const string Manage = "Finance.Sponsorships.Manage";
        public const string RecordPayment = "Finance.Sponsorships.RecordPayment";
    }

    /// <summary>SE-1 (sponsor engine): programs, commitments, enrollments, support entries and orders.</summary>
    public static class Programs
    {
        public const string View = "Finance.Programs.View";
        public const string Manage = "Finance.Programs.Manage";
        public const string Enroll = "Finance.Programs.Enroll";
        public const string Orders = "Finance.Programs.Orders";
        public const string Approve = "Finance.Programs.Approve";
    }

    public static class Reconciliation
    {
        public const string View = "Finance.Reconciliation.View";
        public const string Prepare = "Finance.Reconciliation.Prepare";
        public const string Approve = "Finance.Reconciliation.Approve";
    }

    public static class Reports
    {
        public const string View = "Finance.Reports.View";
        public const string Export = "Finance.Reports.Export";
    }

    public static class Dashboard
    {
        public const string View = "Finance.Dashboard.View";
    }

    /// <summary>Rev. 2: interest-free loans «القرض الحسن».</summary>
    public static class Loans
    {
        public const string View = "Finance.Loans.View";

        /// <summary>Borrowers, register, edit, cancel, payout request.</summary>
        public const string Manage = "Finance.Loans.Manage";

        /// <summary>Collections and contact log.</summary>
        public const string Collect = "Finance.Loans.Collect";

        /// <summary>Concurrent loans, collection review.</summary>
        public const string Approve = "Finance.Loans.Approve";

        /// <summary>Request a write-off of the remaining balance (D-R2-3).</summary>
        public const string WriteOff = "Finance.Loans.WriteOff";

        /// <summary>Centers, villages, projects, products, loan settings.</summary>
        public const string Setup = "Finance.Loans.Setup";
    }

    /// <summary>Rev. 2: simple entries «تسويات بسيطة».</summary>
    public static class Entries
    {
        public const string View = "Finance.Entries.View";

        /// <summary>Templates E1-E4.</summary>
        public const string Create = "Finance.Entries.Create";

        public const string Approve = "Finance.Entries.Approve";

        /// <summary>E5 forgive and E6 free entry.</summary>
        public const string Free = "Finance.Entries.Free";
    }

    /// <summary>Rev. 2: fixed assets «الأصول الثابتة».</summary>
    public static class Assets
    {
        public const string View = "Finance.Assets.View";
        public const string Manage = "Finance.Assets.Manage";
        public const string Dispose = "Finance.Assets.Dispose";
        public const string Depreciate = "Finance.Assets.Depreciate";
    }

    /// <summary>Rev. 2: payroll posting «ترحيل الرواتب».</summary>
    public static class Payroll
    {
        public const string View = "Finance.Payroll.View";
        public const string Post = "Finance.Payroll.Post";
    }
}
