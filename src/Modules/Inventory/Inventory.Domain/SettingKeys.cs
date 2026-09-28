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

    /// <summary>KS-A1 (S6/D2): <c>Kitchen</c> (default) | <c>Inventory</c> | <c>Both</c> - which module
    /// may operate the kitchen stores. Category <c>Kitchen</c>.</summary>
    public const string KitchenStoreManagedFrom = "Inventory.KitchenStoreManagedFrom";
}
