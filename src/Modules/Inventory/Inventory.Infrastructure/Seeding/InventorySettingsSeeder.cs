using Inventory.Domain;
using Inventory.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Seeding;

/// <summary>FR §20's seven settings, all under one "Inventory" category - unlike Hr's own
/// `SettingsSeeder`, which splits Security/Files/Leave into separate categories, this module has
/// exactly one settings screen's worth, so one category is enough.</summary>
internal static class InventorySettingsSeeder
{
    public static async Task SeedAsync(InventoryDbContext db, CancellationToken ct)
    {
        (string Key, string Value, string Description)[] defaults =
        [
            (SettingKeys.NeedPeriodAnchor, "Calendar", "How a recurring Need's period is anchored: Calendar or Rolling (FR-NED-004)."),
            (SettingKeys.ExpiryWarningDays, "30", "Days ahead of expiry a batch is flagged by the expiry alert job (FR-BAT-005)."),
            (SettingKeys.RequireDistributionProof, "false", "Whether proof of receipt is mandatory before confirming a distribution (FR-DST-005)."),
            (SettingKeys.AdjustmentApprovalThreshold, "0", "Absolute value above which a second confirmer is required for an adjustment; 0 = off (FR-ADJ-003)."),
            (SettingKeys.LowStockCheckIntervalMinutes, "60", "Low-stock background job poll interval, in minutes."),
            (SettingKeys.DefaultWarehouseId, "(none)", "Pre-selected warehouse on operation screens; \"(none)\" means no default."),
            (SettingKeys.TransactionRetentionYears, "7", "Years before stock transactions are eligible for archival (FR-NFR-005)."),
        ];

        foreach ((string key, string value, string description) in defaults)
        {
            if (!await db.Settings.AnyAsync(s => s.Key == key, ct))
            {
                db.Settings.Add(Setting.Seed(key, value, "Inventory", description));
            }
        }

        // KS-A1 (S6): the kitchen-store management switch, in its own "Kitchen" category.
        if (!await db.Settings.AnyAsync(s => s.Key == SettingKeys.KitchenStoreManagedFrom, ct))
        {
            db.Settings.Add(Setting.Seed(
                SettingKeys.KitchenStoreManagedFrom, "Kitchen", "Kitchen",
                "Which module operates the kitchen stores: Kitchen, Inventory or Both (KS-A1/D2)."));
        }

        // KX (X-D14): the extra-material approval limits, in the same "Kitchen" category.
        foreach ((string key, string value, string description) in new[]
        {
            (SettingKeys.KitchenExtraApprovalLimit, "300",
                "Kitchen extra materials: an extra worth more than this (EGP) needs approval by Kitchen.Extras.Approve (FR-017.7)."),
            (SettingKeys.KitchenExtraApprovalPercent, "10",
                "Kitchen extra materials: an extra worth more than this percentage of the order's planned material cost needs approval (FR-017.7)."),
        })
        {
            if (!await db.Settings.AnyAsync(s => s.Key == key, ct))
            {
                db.Settings.Add(Setting.Seed(key, value, "Kitchen", description));
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
