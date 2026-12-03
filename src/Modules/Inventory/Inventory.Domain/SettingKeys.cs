namespace Inventory.Domain;

/// <summary>FR §20's seven settings, referenced by symbol - matching Hr's own
/// <c>SettingKeys</c> convention.</summary>
internal static class SettingKeys
{
    public const string ExpiryWarningDays = "Inventory.ExpiryWarningDays";
    public const string RequireDistributionProof = "Inventory.RequireDistributionProof";
    public const string AdjustmentApprovalThreshold = "Inventory.AdjustmentApprovalThreshold";
    public const string LowStockCheckIntervalMinutes = "Inventory.LowStockCheckIntervalMinutes";
    public const string DefaultWarehouseId = "Inventory.DefaultWarehouseId";
    public const string TransactionRetentionYears = "Inventory.TransactionRetentionYears";

    /// <summary>RVF-LOW (A7): seeded once but read by nothing - <see cref="DefaultWarehouseId"/> and
    /// <see cref="TransactionRetentionYears"/>. Their rows stay (BR-007); the settings list leaves them out and an update
    /// answers 404, so nobody tunes a value that changes nothing. Fresh databases no longer seed them.</summary>
    public static readonly IReadOnlySet<string> Unused = new HashSet<string>(StringComparer.Ordinal) { DefaultWarehouseId, TransactionRetentionYears, ExpiryWarningDays }; // INV3 P5: ExpiryWarningDays - no expiry in V3

    /// <summary>KS-A1 (S6/D2): <c>Kitchen</c> (default) | <c>Inventory</c> | <c>Both</c> - which module
    /// may operate the kitchen stores. Category <c>Kitchen</c>.</summary>
    public const string KitchenStoreManagedFrom = "Inventory.KitchenStoreManagedFrom";

    /// <summary>KX (FR-017.7, X-D2/X-D14): an extra material above this value (EGP) needs approval. Category
    /// <c>Kitchen</c>; a decimal ≥ 0.</summary>
    public const string KitchenExtraApprovalLimit = "Kitchen.ExtraApprovalLimit";

    /// <summary>KX: ... or above this percentage of the order's planned material cost. Category <c>Kitchen</c>; 0..100.</summary>
    public const string KitchenExtraApprovalPercent = "Kitchen.ExtraApprovalPercent";

    /// <summary>KH (kitchen home): the target cost per serving (EGP) the dashboard compares against. Category
    /// <c>Kitchen</c>; <c>(none)</c> (no target) or a decimal 0..1e9.</summary>
    public const string KitchenMealCostTarget = "Kitchen.MealCostTarget";

    /// <summary>KH: the kitchen fund is «low» when its balance covers fewer than this many days of average spend.
    /// Category <c>Kitchen</c>; 1..365.</summary>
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
