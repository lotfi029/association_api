using Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Settings;

/// <summary>Typed reads over the flat <c>Setting</c> key-value store, matching Hr's own
/// per-handler <c>ReadInt</c>/<c>ReadBool</c> shape (no generic "get by key" query exists there
/// either) - centralized here since three call sites (N7's <c>ConfirmDistributionHandler</c>,
/// N8's <c>ConfirmAdjustmentHandler</c>, and this session's own <c>LowStockJob</c>/
/// <c>ExpiryAlertJob</c>) all need the same handful of keys, unlike Hr's Policy feature which
/// reads its own dedicated key set exactly once.</summary>
internal static class InventorySettingsReader
{
    public static async Task<bool> GetBoolAsync(InventoryDbContext db, string key, bool fallback, CancellationToken ct)
    {
        string? raw = await db.Settings.Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return raw is not null && bool.TryParse(raw, out bool value) ? value : fallback;
    }

    public static async Task<decimal> GetDecimalAsync(InventoryDbContext db, string key, decimal fallback, CancellationToken ct)
    {
        string? raw = await db.Settings.Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return raw is not null && decimal.TryParse(raw, out decimal value) ? value : fallback;
    }

    public static async Task<int> GetIntAsync(InventoryDbContext db, string key, int fallback, CancellationToken ct)
    {
        string? raw = await db.Settings.Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return raw is not null && int.TryParse(raw, out int value) ? value : fallback;
    }

    public static async Task<TEnum> GetEnumAsync<TEnum>(InventoryDbContext db, string key, TEnum fallback, CancellationToken ct) where TEnum : struct, Enum
    {
        string? raw = await db.Settings.Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return raw is not null && Enum.TryParse(raw, out TEnum value) ? value : fallback;
    }
}
