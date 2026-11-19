using BuildingBlocks.Persistence;
using Hr.Domain;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// Only the <see cref="SettingKeys"/> this module actually reads - Association's own
/// `SettingsSeeder.cs` seeds ~40 keys across Attendance/Device/Session/Files/Audit/Notifications/
/// Leave/Smtp/Inventory, none of which any handler in this repository reads (those modules are
/// out of scope). Seeding a key nothing consumes is dead weight a later session would have to
/// notice and explain, not a harmless port. HR-REDESIGN: the three <c>Leave</c> keys are no longer
/// seeded (the leave feature is removed), nor the three <c>Files</c> keys (employee files are
/// removed); existing rows stay.
/// </summary>
internal static class SettingsSeeder
{
    public static async Task SeedAsync(HrDbContext db, CancellationToken ct)
    {
        (string Key, string Value)[] defaults =
        [
            (SettingKeys.SecurityPasswordMaxAgeDays, "90"),
            (SettingKeys.SecurityPasswordMinLength, "8"),
            (SettingKeys.SecurityPasswordRequireUppercase, "true"),
            (SettingKeys.SecurityPasswordRequireLowercase, "true"),
            (SettingKeys.SecurityPasswordRequireDigit, "true"),
            (SettingKeys.SecurityPasswordRequireSymbol, "false"),
            (SettingKeys.SecurityPasswordHistoryCount, "5"),
            (SettingKeys.PermissionsExpiringSoonDays, "7"),
        ];

        foreach ((string key, string value) in defaults)
        {
            if (!await db.Settings.AnyAsync(s => s.Key == key, ct))
            {
                db.Settings.Add(Setting.Seed(key, value, "Security").ValueOrThrow());
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
