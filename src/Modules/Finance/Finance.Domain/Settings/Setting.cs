using SharedKernel;

namespace Finance.Domain.Settings;

/// <summary>O9: Finance's own key-value settings, <c>fin.Settings</c> - a copy of <c>Inventory.Domain.Settings.Setting</c>
/// (string key as the primary key, <see cref="IAuditable"/>, an <c>xmin</c> concurrency token), edited through the borrowed
/// <c>Settings.View</c>/<c>Settings.Update</c> permissions like Inventory's. Every key exists from <c>FinanceSeeder</c>; a
/// handler never creates one.</summary>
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
