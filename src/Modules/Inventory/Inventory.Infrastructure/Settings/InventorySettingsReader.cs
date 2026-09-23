using System.Globalization;
using Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Settings;

/// <summary>Typed reads over the flat <c>Setting</c> key-value store, matching Hr's own
/// per-handler <c>ReadInt</c>/<c>ReadBool</c> shape (no generic "get by key" query exists there
/// either) - centralized here since three call sites (N7's <c>ConfirmDistributionHandler</c>,
/// N8's <c>ConfirmAdjustmentHandler</c>, and this session's own <c>LowStockJob</c>/
/// <c>ExpiryAlertJob</c>) all need the same handful of keys, unlike Hr's Policy feature which
/// reads its own dedicated key set exactly once.
/// <para>
/// <b>INV-FIX-0/I2: numeric and enum reads are culture-invariant, not
/// <c>CultureInfo.CurrentCulture</c>.</b> Settings are written in invariant form
/// (<see cref="Inventory.Infrastructure.Seeding.InventorySettingsSeeder"/> seeds plain ASCII
/// digits, and <c>UpdateInventorySettingHandler</c> stores the raw value as-is), but a request's
/// <c>CurrentCulture</c> defaults to <c>ar</c> (<c>Api/DI.cs</c>'s <c>UseRequestLocalization</c>),
/// while a background job (<see cref="Inventory.Infrastructure.Jobs.LowStockJob"/>/
/// <see cref="Inventory.Infrastructure.Jobs.ExpiryAlertJob"/>) has no request culture at all -
/// the same value could misparse depending only on who reads it. Matches the fix already applied
/// at FIX-9/I2 to Hr's own settings readers (<c>FileValidation.ReadIntSettingAsync</c>,
/// <c>PasswordComplexity.ReadInt</c>, <c>LeavePolicyValidation</c>).
/// </para>
/// </summary>
internal static class InventorySettingsReader
{
    public static async Task<bool> GetBoolAsync(InventoryDbContext db, string key, bool fallback, CancellationToken ct)
    {
        string? raw = await db.Settings.Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        // bool.TryParse has no culture-sensitive overload - "true"/"false" parse the same in every
        // culture, so this one is already invariant.
        return raw is not null && bool.TryParse(raw, out bool value) ? value : fallback;
    }

    public static async Task<decimal> GetDecimalAsync(InventoryDbContext db, string key, decimal fallback, CancellationToken ct)
    {
        string? raw = await db.Settings.Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return raw is not null && decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value)
            ? value
            : fallback;
    }

    public static async Task<int> GetIntAsync(InventoryDbContext db, string key, int fallback, CancellationToken ct)
    {
        string? raw = await db.Settings.Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return raw is not null && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : fallback;
    }

    public static async Task<TEnum> GetEnumAsync<TEnum>(InventoryDbContext db, string key, TEnum fallback, CancellationToken ct) where TEnum : struct, Enum
    {
        string? raw = await db.Settings.Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return raw is not null && Enum.TryParse(raw, ignoreCase: true, out TEnum value) && Enum.IsDefined(value)
            ? value
            : fallback;
    }
}
