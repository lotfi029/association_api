using Inventory.Domain.Errors;
using SharedKernel;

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
/// <para>
/// <b>INV-FIX-5/M2:</b> implements <see cref="IAuditable"/>, unlike Hr's own <c>Setting</c> (a
/// pre-existing asymmetry the review flagged for Inventory specifically, not something this
/// session ports back onto Hr) - <c>AuditSaveChangesInterceptor</c> reads a row's primary key
/// generically via <c>EntityEntry.Metadata.FindPrimaryKey()</c>, so a string key needs no special
/// handling to land in <c>shared.audit_logs</c>. Also gained a Postgres <c>xmin</c> concurrency
/// token (<c>SettingConfiguration</c>), matching FIX-2/RefreshToken's own precedent - two
/// concurrent writes to the same setting key should conflict, not silently last-write-win.
/// </para>
/// </summary>
internal sealed class Setting : IAuditable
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
    public static Result<Setting> Seed(string key, string value, string category, string? description = null)
    {
        if (DomainErrors.Blank(key))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(value))
        {
            return DomainErrors.ValueRequired;
        }

        if (DomainErrors.Blank(category))
        {
            return DomainErrors.ValueRequired;
        }

        return new Setting { Key = key, Value = value, Category = category, Description = description };
    }

    public Result SetValue(string value, Guid modifiedBy, DateTimeOffset now)
    {
        if (DomainErrors.Blank(value))
        {
            return DomainErrors.ValueRequired;
        }

        Value = value;
        ModifiedBy = modifiedBy;
        ModifiedAt = now;

        return Result.Success();
    }
}
