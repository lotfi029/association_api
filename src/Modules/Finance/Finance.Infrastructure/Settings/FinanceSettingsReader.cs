using System.Globalization;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Settings;

/// <summary>Typed, culture-invariant reads over <c>fin.Settings</c> - a copy of <c>InventorySettingsReader</c> (INV-FIX-0/I2:
/// a request's culture is <c>ar</c>, so a parse must never depend on it).</summary>
internal static class FinanceSettingsReader
{
    public static async Task<bool> GetBoolAsync(FinanceDbContext db, string key, bool fallback, CancellationToken ct)
    {
        string? raw = await Raw(db, key, ct);
        return raw is not null && bool.TryParse(raw, out bool value) ? value : fallback;
    }

    public static async Task<int> GetIntAsync(FinanceDbContext db, string key, int fallback, CancellationToken ct)
    {
        string? raw = await Raw(db, key, ct);
        return raw is not null && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
    }

    public static async Task<TEnum> GetEnumAsync<TEnum>(FinanceDbContext db, string key, TEnum fallback, CancellationToken ct) where TEnum : struct, Enum
    {
        string? raw = await Raw(db, key, ct);
        return EnumInput.TryParseDefined(raw, out TEnum value) ? value : fallback;
    }

    public static async Task<decimal> GetDecimalAsync(FinanceDbContext db, string key, decimal fallback, CancellationToken ct)
    {
        string? raw = await Raw(db, key, ct);
        return raw is not null && decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value) ? value : fallback;
    }

    /// <summary>A <c>yyyy-MM-dd</c> date, or null for the "(none)" sentinel (or anything unparseable).</summary>
    public static async Task<DateOnly?> GetDateAsync(FinanceDbContext db, string key, CancellationToken ct)
    {
        string? raw = await Raw(db, key, ct);
        return raw is not null && DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly value)
            ? value
            : null;
    }

    public static async Task<string> GetStringAsync(FinanceDbContext db, string key, string fallback, CancellationToken ct) =>
        await Raw(db, key, ct) ?? fallback;

    private static Task<string?> Raw(FinanceDbContext db, string key, CancellationToken ct) =>
        db.Settings.Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
}
