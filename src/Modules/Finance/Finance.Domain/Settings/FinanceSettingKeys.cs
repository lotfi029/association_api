namespace Finance.Domain.Settings;

/// <summary>The keys of <c>fin.Settings</c>, seeded by <c>FinanceSeeder</c>.</summary>
internal static class FinanceSettingKeys
{
    /// <summary>Retired by NOAPP (2026-12-10: no approval step, so no maker-checker): never read, listed or seeded; an
    /// existing row stays (BR-007).</summary>
    public const string RequireDifferentApprover = "Finance.RequireDifferentApprover";

    /// <summary>Rev. 2 (D-R2-18, SR-7.3): the smallest cost an asset could have. Retired by RAP (2026-12: fixed assets
    /// removed): never read or seeded; an existing row stays (BR-007).</summary>
    public const string AssetsMinValue = "Finance.Assets.MinValue";

    /// <summary>Keys kept in the table but no longer used - hidden from the settings list and refused on update.</summary>
    public static readonly string[] Unused = [RequireDifferentApprover, AssetsMinValue, EntriesOpeningBalancesUntil];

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

    /// <summary>The last date an opening-balance entry could carry. Retired with the simple entries: never read or seeded; an
    /// existing row stays (BR-007).</summary>
    public const string EntriesOpeningBalancesUntil = "Finance.Entries.OpeningBalancesUntil";

    /// <summary>How many days an account may go without a cash count or a bank check before it is asked for (default 30): on the finance
    /// home, in the accounts list and in the notifications.</summary>
    public const string AccountsCheckAfterDays = "Finance.Accounts.CheckAfterDays";

    /// <summary>The account every money need starts with: an account id or <see cref="NoDate"/> (not set).</summary>
    public const string NeedsDefaultAccountId = "Finance.Needs.DefaultAccountId";

    /// <summary>The stored form of "no date" / "not set" (D-2): <c>Setting</c> refuses a blank value.</summary>
    public const string NoDate = "(none)";
}
