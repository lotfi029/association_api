namespace Inventory.Domain.Settings;

/// <summary>FR §20. A generic key-value configuration row, matching Hr's own <c>Setting</c> shape
/// exactly (H1's own port of Association's <c>shared.Settings</c>) - Inventory owns its own copy
/// in the <c>inv</c> schema rather than sharing Hr's <c>hr.settings</c> table, since this
/// codebase's own rule is one schema per module, not a literal cross-module shared table despite
/// the FR document's own "shared.Settings" wording (that names the SHAPE Association ports from,
/// per H1's own precedent for the identical wording, not a literal schema to join into).
/// <para>
/// No <c>Entity</c> base - the string <see cref="Key"/> IS the primary key, matching Hr's own
/// <c>Setting</c>.
/// </para>
/// </summary>
internal sealed class Setting
{
    private Setting()
    {
    }

    public string Key { get; private set; } = null!;
    public string Value { get; private set; } = null!;
    public string Category { get; private set; } = null!;
    public string? Description { get; private set; }
    public DateTimeOffset? ModifiedAt { get; private set; }
    public Guid? ModifiedBy { get; private set; }

    /// <summary>Seeding only - every setting exists from <c>InventorySettingsSeeder</c>, never
    /// created ad hoc by a feature handler.</summary>
    public static Setting Seed(string key, string value, string category, string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        return new Setting { Key = key, Value = value, Category = category, Description = description };
    }

    public void SetValue(string value, Guid modifiedBy, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
        ModifiedBy = modifiedBy;
        ModifiedAt = now;
    }
}
