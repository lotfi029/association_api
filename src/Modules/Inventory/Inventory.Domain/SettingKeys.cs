namespace Inventory.Domain;

/// <summary>FR §20's seven settings, referenced by symbol - matching Hr's own
/// <c>SettingKeys</c> convention.</summary>
internal static class SettingKeys
{
    public const string ExpiryWarningDays = "Inventory.ExpiryWarningDays";
    public const string RequireDistributionProof = "Inventory.RequireDistributionProof";
    public const string AdjustmentApprovalThreshold = "Inventory.AdjustmentApprovalThreshold";
    /// <summary>Retired with the low-stock job it timed (association_docs#293). In <see cref="Unused"/>; its row stays (BR-007).</summary>
    public const string LowStockCheckIntervalMinutes = "Inventory.LowStockCheckIntervalMinutes";
    /// <summary>The warehouse every need draft starts with: a warehouse id or <see cref="None"/>. Unused until the needs
    /// journey gave it a reader (<c>IWarehouseDirectory.GetNeedsDefaultAsync</c>).</summary>
    public const string DefaultWarehouseId = "Inventory.DefaultWarehouseId";

    /// <summary>The stored form of "not set": <c>Setting</c> refuses a blank value.</summary>
    public const string None = "(none)";

    public const string TransactionRetentionYears = "Inventory.TransactionRetentionYears";

    /// <summary>RVF-LOW (A7): seeded once but read by nothing, such as
    /// <see cref="TransactionRetentionYears"/>. Their rows stay (BR-007); the settings list leaves them out and an update
    /// answers 404, so nobody tunes a value that changes nothing. Fresh databases no longer seed them.</summary>
    public static readonly IReadOnlySet<string> Unused = new HashSet<string>(StringComparer.Ordinal) { TransactionRetentionYears, ExpiryWarningDays, KitchenFundWarnDays, KitchenStoreManagedFrom, AdjustmentApprovalThreshold, LowStockCheckIntervalMinutes }; // APPROVALS-REMOVED (2026-12-10): AdjustmentApprovalThreshold - an adjustment is finished by its creator // INV3 P5: ExpiryWarningDays - no expiry in V3; KL (2026-12-05): KitchenFundWarnDays - no fund panel on the kitchen home

    /// <summary>KS-A1 (S6/D2), retired by KL-A6 (2026-12-05): the managed-from mode is gone with the hidden
    /// kitchen store. In <see cref="Unused"/>; its row stays (BR-007).</summary>
    public const string KitchenStoreManagedFrom = "Inventory.KitchenStoreManagedFrom";

    /// <summary>KH (kitchen home): the target cost per serving (EGP) the dashboard compares against. Category
    /// <c>Kitchen</c>; <c>(none)</c> (no target) or a decimal 0..1e9.</summary>
    public const string KitchenMealCostTarget = "Kitchen.MealCostTarget";

    /// <summary>KH: the kitchen fund warning in days. Retired by KL (2026-12-05: no fund panel on the kitchen home) - listed in
    /// <see cref="Unused"/>; its row stays (BR-007), fresh databases no longer seed it.</summary>
    public const string KitchenFundWarnDays = "Kitchen.FundWarnDays";

    /// <summary>LR (D8): a Fixed lending's default period in days (a product's <c>DefaultLoanDays</c> overrides it). Category
    /// <c>Lending</c>.</summary>
    public const string LendingDefaultPeriodDays = "Lending.DefaultPeriodDays";

    /// <summary>LR (D8): the «قرب الموعد» window in days.</summary>
    public const string LendingDueSoonDays = "Lending.DueSoonDays";

    /// <summary>LR (D8): an Open lending older than this many days is listed «مفتوحة منذ مدة طويلة».</summary>
    public const string LendingOpenFollowUpDays = "Lending.OpenFollowUpDays";

    /// <summary>LR (D4): the signed pledge must be uploaded before handover.</summary>
    public const string LendingPledgeRequired = "Lending.PledgeRequired";
}
