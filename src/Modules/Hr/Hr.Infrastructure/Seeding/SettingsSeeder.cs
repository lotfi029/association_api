using BuildingBlocks.Persistence;
using Hr.Domain;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// Only the <see cref="SettingKeys"/> this module actually reads - Association's own
/// `SettingsSeeder.cs` seeds ~40 keys across Attendance/Device/Session/Files/Audit/Notifications/
/// Leave/Smtp/Inventory, none of which any handler in this repository reads (those modules are
/// out of scope). Seeding a key nothing consumes is dead weight a later session would have to
/// notice and explain, not a harmless port. The <c>Leave</c> category (LEAVE-2/C1) is a genuine
/// exception to "ported from Association" - these three keys are new policy for the rebuilt leave
/// domain, per the owner's own spec, not a port of anything Association seeds.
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

        (string Key, string Value)[] fileDefaults =
        [
            (SettingKeys.FilesProfileImageMaxMb, "2"),
            (SettingKeys.FilesMaxSizeMb, "10"),
            (SettingKeys.FilesAllowedExtensions, ".pdf,.jpg,.jpeg,.png"),
        ];

        (string Key, string Value)[] leaveDefaults =
        [
            (SettingKeys.LeavePermissionMaxHoursPerRequest, "4"),
            (SettingKeys.LeavePermissionMaxHoursPerMonth, "12"),
            (SettingKeys.LeaveAnnualDefaultDays, "21"),
        ];

        foreach ((string key, string value) in defaults)
        {
            if (!await db.Settings.AnyAsync(s => s.Key == key, ct))
            {
                db.Settings.Add(Setting.Seed(key, value, "Security").ValueOrThrow());
            }
        }

        foreach ((string key, string value) in fileDefaults)
        {
            if (!await db.Settings.AnyAsync(s => s.Key == key, ct))
            {
                db.Settings.Add(Setting.Seed(key, value, "Files").ValueOrThrow());
            }
        }

        foreach ((string key, string value) in leaveDefaults)
        {
            if (!await db.Settings.AnyAsync(s => s.Key == key, ct))
            {
                db.Settings.Add(Setting.Seed(key, value, "Leave").ValueOrThrow());
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
