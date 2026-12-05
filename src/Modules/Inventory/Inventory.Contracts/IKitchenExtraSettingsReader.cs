namespace Inventory.Contracts;

/// <summary>Kitchen settings kept in <c>inv.Settings</c> (category Kitchen) because Kitchen has no settings store. Read on every
/// call - <c>InventorySettingsReader</c> has no cache (review C11), so there is nothing to invalidate. KL (2026-12-05): the two
/// extra-material approval limits are gone (an extra never needs approval).</summary>
public interface IKitchenExtraSettingsReader
{
    /// <summary>KH: the kitchen home's setting, read on every call.</summary>
    Task<KitchenHomeSettings> GetHomeAsync(CancellationToken ct = default);
}

/// <summary>KH: <paramref name="MealCostTarget"/> null = no target. KL (2026-12-05) retired the fund warning setting.</summary>
public sealed record KitchenHomeSettings(decimal? MealCostTarget);

