using BuildingBlocks;
using Inventory.Contracts;
using Inventory.Domain.Enums;
using Kitchen.Contracts;

namespace Inventory.Infrastructure.Access;

/// <summary>DA-1: the six kinds, their wire names and the permission set each one's own list accepts.</summary>
internal static class InventoryDocumentKinds
{
    public const string Receipt = "receipt";
    public const string Distribution = "distribution";
    public const string Transfer = "transfer";
    public const string Adjustment = "adjustment";
    public const string Return = "return";
    public const string KitchenIssue = "kitchen-issue";

    public static readonly IReadOnlyList<string> All = [Receipt, Distribution, Transfer, Adjustment, Return, KitchenIssue];

    /// <summary>A kind is included only when the caller holds a permission its own list route accepts
    /// (<c>ReceivingEndpoints</c> and the others: receipts, transfers, adjustments and kitchen issues also take
    /// <c>Kitchen.Store.View</c>; distributions and returns only their own View).</summary>
    public static bool CanRead(string kind, ICurrentUser user) => kind switch
    {
        Receipt => user.HasPermission(InventoryPermissions.Receipts.View) || user.HasPermission(KitchenPermissions.Store.View),
        Distribution => user.HasPermission(InventoryPermissions.Distributions.View),
        Transfer => user.HasPermission(InventoryPermissions.Transfers.View) || user.HasPermission(KitchenPermissions.Store.View),
        Adjustment => user.HasPermission(InventoryPermissions.Adjustments.View) || user.HasPermission(KitchenPermissions.Store.View),
        Return => user.HasPermission(InventoryPermissions.Returns.View),
        KitchenIssue => user.HasPermission(InventoryPermissions.KitchenIssues.View) || user.HasPermission(KitchenPermissions.Store.View),
        _ => false,
    };

    /// <summary>The status name of a kind's stored byte (every status enum is a byte; transfers differ).</summary>
    public static string StatusName(string kind, byte code) => kind switch
    {
        Transfer => ((TransferStatus)code).ToString(),
        Adjustment => ((AdjustmentStatus)code).ToString(),
        _ => ((ReceiptStatus)code).ToString(), // Draft 1 / Confirmed 2 / Cancelled 3 — shared by receipts, distributions, returns, kitchen issues
    };
}
