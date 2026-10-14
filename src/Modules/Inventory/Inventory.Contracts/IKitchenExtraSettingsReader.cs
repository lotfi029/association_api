namespace Inventory.Contracts;

/// <summary>KX (FR-017.7, X-D14): the two extra-material approval limits, kept in <c>inv.Settings</c> (category
/// Kitchen, beside <c>Inventory.KitchenStoreManagedFrom</c>) because Kitchen has no settings store. Read on every call -
/// <c>InventorySettingsReader</c> has no cache (review C11), so there is nothing to invalidate.</summary>
public interface IKitchenExtraSettingsReader
{
    Task<KitchenExtraLimits> GetAsync(CancellationToken ct = default);
}

/// <summary>An extra needs approval when its value is above <paramref name="ApprovalLimit"/> (EGP) or above
/// <paramref name="ApprovalPercent"/> % of the order's planned material cost (X-D2).</summary>
public sealed record KitchenExtraLimits(decimal ApprovalLimit, decimal ApprovalPercent);
