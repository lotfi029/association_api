using BuildingBlocks.Messaging;
using Inventory.Contracts.Settings;
using Inventory.Domain;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Settings;

/// <summary>Settings.View (borrowed, matching every other small Inventory lookup - FR §20's own
/// wording, "permissions Settings.View/Settings.Update").</summary>
internal sealed class GetInventorySettingsHandler(InventoryDbContext db) : IQueryHandler<GetInventorySettingsQuery, IReadOnlyList<InventorySettingItem>>
{
    public async Task<Result<IReadOnlyList<InventorySettingItem>>> HandleAsync(GetInventorySettingsQuery query, CancellationToken ct = default)
    {
        string[] unused = [.. SettingKeys.Unused];
        List<InventorySettingItem> settings = await db.Settings
            .Where(s => !unused.Contains(s.Key)) // RVF-LOW (A7)
            .OrderBy(s => s.Key)
            .Select(s => new InventorySettingItem(s.Key, s.Value, s.Category, s.Description))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<InventorySettingItem>>(settings);
    }
}
