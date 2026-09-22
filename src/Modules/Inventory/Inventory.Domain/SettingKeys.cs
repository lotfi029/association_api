namespace Inventory.Domain;

/// <summary>FR §20's seven settings, referenced by symbol - matching Hr's own
/// <c>SettingKeys</c> convention.</summary>
internal static class SettingKeys
{
    public const string NeedPeriodAnchor = "Inventory.NeedPeriodAnchor";
    public const string ExpiryWarningDays = "Inventory.ExpiryWarningDays";
    public const string RequireDistributionProof = "Inventory.RequireDistributionProof";
    public const string AdjustmentApprovalThreshold = "Inventory.AdjustmentApprovalThreshold";
    public const string LowStockCheckIntervalMinutes = "Inventory.LowStockCheckIntervalMinutes";
    public const string DefaultWarehouseId = "Inventory.DefaultWarehouseId";
    public const string TransactionRetentionYears = "Inventory.TransactionRetentionYears";
}
