using Finance.Domain.Errors;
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
