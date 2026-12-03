using Finance.Contracts.Funds;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Seeding;

/// <summary>KPW: every warehouse names a fund. Fills any warehouse still without one - a kitchen store with the system
/// Kitchen fund, any other with the system General fund. Idempotent (only null rows); a no-op until Finance has seeded its
/// funds (a fresh database's first boot), so the next boot completes it. The <c>KPWWarehouseFund</c> migration does the same
/// once for existing databases.</summary>
internal static class WarehouseFundSeeder
{
    public static async Task SeedAsync(InventoryDbContext db, IFundDirectory funds, CancellationToken ct)
    {
        if (!await db.Warehouses.AnyAsync(w => w.FundId == null, ct))
        {
            return;
        }

        SystemFundIds system = await funds.GetSystemFundsAsync(ct);
        if (system.General is { } general)
        {
            await db.Warehouses.Where(w => w.FundId == null && w.KitchenId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(w => w.FundId, general), ct);
        }

        if ((system.Kitchen ?? system.General) is { } kitchen)
        {
            await db.Warehouses.Where(w => w.FundId == null && w.KitchenId != null)
                .ExecuteUpdateAsync(s => s.SetProperty(w => w.FundId, kitchen), ct);
        }
    }
}
