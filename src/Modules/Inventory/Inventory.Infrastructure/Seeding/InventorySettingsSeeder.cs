using BuildingBlocks.Persistence;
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
            (SettingKeys.RequireDistributionProof, "false", "Whether proof of receipt is mandatory before confirming a distribution (FR-DST-005)."),
            (SettingKeys.AdjustmentApprovalThreshold, "0", "Absolute value above which a second confirmer is required for an adjustment; 0 = off (FR-ADJ-003)."),
            (SettingKeys.LowStockCheckIntervalMinutes, "60", "Low-stock background job poll interval, in minutes."),
        ];

        foreach ((string key, string value, string description) in defaults)
        {
            if (!await db.Settings.AnyAsync(s => s.Key == key, ct))
            {
                db.Settings.Add(Setting.Seed(key, value, "Inventory", description).ValueOrThrow());
            }
        }

        // KS-A1 (S6): the kitchen-store management switch, in its own "Kitchen" category.
        if (!await db.Settings.AnyAsync(s => s.Key == SettingKeys.KitchenStoreManagedFrom, ct))
        {
            db.Settings.Add(Setting.Seed(
                SettingKeys.KitchenStoreManagedFrom, "Kitchen", "Kitchen",
                "Which module operates the kitchen stores: Kitchen, Inventory or Both (KS-A1/D2).").ValueOrThrow());
        }

        // KX (X-D14): the extra-material approval limits, in the same "Kitchen" category.
        foreach ((string key, string value, string description) in new[]
        {
            (SettingKeys.KitchenExtraApprovalLimit, "300",
                "Kitchen extra materials: an extra worth more than this (EGP) needs approval by Kitchen.Extras.Approve (FR-017.7)."),
            (SettingKeys.KitchenExtraApprovalPercent, "10",
                "Kitchen extra materials: an extra worth more than this percentage of the order's planned material cost needs approval (FR-017.7)."),
            // KH: the kitchen home's meal cost target and fund warning.
            (SettingKeys.KitchenMealCostTarget, "(none)",
                "Kitchen home: the target cost per serving (EGP) the meal cost chart compares against; (none) = no target."),
            (SettingKeys.KitchenFundWarnDays, "10",
                "Kitchen home: warn when the kitchen fund's balance covers fewer than this many days of average spend."),
        })
        {
            if (!await db.Settings.AnyAsync(s => s.Key == key, ct))
            {
                db.Settings.Add(Setting.Seed(key, value, "Kitchen", description).ValueOrThrow());
            }
        }

        // LR (D4, D8): the lending settings, category "Lending".
        foreach ((string key, string value, string description) in new[]
        {
            (SettingKeys.LendingDefaultPeriodDays, "90", "Lending: default period of a fixed lending, in days (a product can override it)."),
            (SettingKeys.LendingDueSoonDays, "7", "Lending: a fixed lending due within this many days is shown as due soon."),
            (SettingKeys.LendingOpenFollowUpDays, "180", "Lending: an open lending older than this many days is listed for follow-up."),
            (SettingKeys.LendingPledgeRequired, "false", "Lending: the signed pledge must be uploaded before handover (optional by default)."),
        })
        {
            if (!await db.Settings.AnyAsync(s => s.Key == key, ct))
            {
                db.Settings.Add(Setting.Seed(key, value, "Lending", description).ValueOrThrow());
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
