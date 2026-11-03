namespace Finance.Domain.Settings;

/// <summary>The keys of <c>fin.Settings</c>, seeded by <c>FinanceSeeder</c>.</summary>
internal static class FinanceSettingKeys
{
    /// <summary>O3: false (default) lets a creator who holds the approve permission approve their own document;
    /// true restores the strict maker-checker rule (409 <c>Finance.SelfApproval</c> / <c>Reconciliation.SelfApproval</c>).</summary>
    public const string RequireDifferentApprover = "Finance.RequireDifferentApprover";

    /// <summary>D-FIN-17 / O4: the global grace days before an installment is overdue (a sponsor can override it).</summary>
    public const string SponsorshipGraceDays = "Finance.SponsorshipGraceDays";

    /// <summary>SPM (plan §2): «يوم الانتقال للشهر التالي» - after this day a paid-up month shows the next month (1-28).</summary>
    public const string SponsorshipMonthSwitchDay = "Finance.Sponsorships.MonthSwitchDay";

    /// <summary>The cash-count denominations, comma-separated, invariant culture.</summary>
    public const string CashDenominations = "Finance.CashDenominations";

    /// <summary>D-FIN-23: the attachment size limit in MB.</summary>
    public const string AttachmentMaxMb = "Finance.AttachmentMaxMb";

    /// <summary>D-FIN-23: the attachment extensions allowed, comma-separated.</summary>
    public const string AttachmentAllowedExtensions = "Finance.AttachmentAllowedExtensions";

    /// <summary>Rev. 2 (D-R2-18, SR-5.1): days from registration to execution for a new loan (default 0).</summary>
    public const string LoansDaysToExecution = "Finance.Loans.DaysToExecution";

    /// <summary>Rev. 2 (D-R2-18, SR-5.1): grace days before an installment is late (default 5). Statuses are computed on
    /// read, so a change applies to every loan at once - as in the sheet.</summary>
    public const string LoansLateGraceDays = "Finance.Loans.LateGraceDays";

    /// <summary>Rev. 2 (D-R2-18, SR-7.3): the smallest cost an asset may have (default 5,000).</summary>
    public const string AssetsMinValue = "Finance.Assets.MinValue";

    /// <summary>Rev. 2 (D-R2-18): the last date an E4 opening-balance entry may carry. <see cref="NoDate"/> (the
    /// default) refuses every E4 (409 <c>Entry.OpeningClosed</c>).</summary>
    public const string EntriesOpeningBalancesUntil = "Finance.Entries.OpeningBalancesUntil";

    /// <summary>The stored form of "no date" (D-2): <c>Setting</c> refuses a blank value.</summary>
    public const string NoDate = "(none)";
}
