namespace Finance.Domain.Settings;

/// <summary>The keys of <c>fin.Settings</c>, seeded by <c>FinanceSeeder</c>.</summary>
internal static class FinanceSettingKeys
{
    /// <summary>O3: false (default) lets a creator who holds the approve permission approve their own document;
    /// true restores the strict maker-checker rule (409 <c>Finance.SelfApproval</c> / <c>Reconciliation.SelfApproval</c>).</summary>
    public const string RequireDifferentApprover = "Finance.RequireDifferentApprover";

    /// <summary>D-FIN-17 / O4: the global grace days before an installment is overdue (a sponsor can override it).</summary>
    public const string SponsorshipGraceDays = "Finance.SponsorshipGraceDays";

    /// <summary>O4: the global overpayment policy, Reject or Credit (a sponsor can override it).</summary>
    public const string SponsorshipOverpaymentPolicy = "Finance.SponsorshipOverpaymentPolicy";

    /// <summary>The cash-count denominations, comma-separated, invariant culture.</summary>
    public const string CashDenominations = "Finance.CashDenominations";

    /// <summary>D-FIN-23: the attachment size limit in MB.</summary>
    public const string AttachmentMaxMb = "Finance.AttachmentMaxMb";

    /// <summary>D-FIN-23: the attachment extensions allowed, comma-separated.</summary>
    public const string AttachmentAllowedExtensions = "Finance.AttachmentAllowedExtensions";
}
