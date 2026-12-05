using Inventory.Contracts;
using Inventory.Domain;

namespace Inventory.Infrastructure.Settings;

/// <summary><see cref="IKitchenExtraSettingsReader"/> over <see cref="InventorySettingsReader"/> - the default stands in for a
/// missing or unreadable row, exactly what the seeder writes.</summary>
internal sealed class KitchenExtraSettingsReader(InventoryDbContext db) : IKitchenExtraSettingsReader
{
    public async Task<KitchenHomeSettings> GetHomeAsync(CancellationToken ct = default)
    {
        decimal target = await InventorySettingsReader.GetDecimalAsync(db, SettingKeys.KitchenMealCostTarget, -1m, ct);
        return new KitchenHomeSettings(target >= 0 ? target : null);
    }
}
