using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Settings;

/// <summary>
/// PNK D4 (owner, 2026-12-04): the production settings - one row (fixed id). <see cref="DefaultFundId"/> and
/// <see cref="DefaultWarehouseId"/> are history: Finance picks the fund, and the default warehouse is the default row of «مخازن المطبخ».
/// </summary>
internal sealed class ProductionSetting : Entity, IAuditable
{
    public static readonly Guid SingletonId = new("6b5f0e1a-2c3d-4e5f-8a9b-0c1d2e3f4a5b");

    private ProductionSetting()
    {
    }

    private ProductionSetting(Guid id)
        : base(id)
    {
    }

    public Guid? DefaultFundId { get; private set; }
    public Guid? DefaultWarehouseId { get; private set; }

    public const int DefaultMealsExpiringHours = 24;
    public const int DefaultDraftOrderDays = 3;

    /// <summary>A meal batch is near its end from this many hours before (association_docs#301).</summary>
    public int MealsExpiringHours { get; private set; } = DefaultMealsExpiringHours;

    /// <summary>A draft order of the kitchen waits too long after this many days (association_docs#301).</summary>
    public int DraftOrderDays { get; private set; } = DefaultDraftOrderDays;

    public const int DefaultLineShortDays = 3;
    public const int DefaultLineFinishDays = 1;

    /// <summary>A line short of materials waits for someone from this many days before its planned day (association_docs#300).</summary>
    public int LineShortDays { get; private set; } = DefaultLineShortDays;

    /// <summary>A line in production waits to be finished after this many days (association_docs#300).</summary>
    public int LineFinishDays { get; private set; } = DefaultLineFinishDays;

    /// <summary>KLF-2 (H2): the last real attempt to retire the hidden kitchen store, kept across restarts.</summary>
    public DateTime? StoreRetirementAttemptAtUtc { get; private set; }

    /// <summary>KLF-2: the last attempt's failure (code, fallback text, message arguments); null once a run succeeds.</summary>
    public string? StoreRetirementFailureCode { get; private set; }

    public string? StoreRetirementFailureDescription { get; private set; }

    public string[]? StoreRetirementFailureArgs { get; private set; }

    public static ProductionSetting New() => new(SingletonId);

    public Result SetMealsExpiringHours(int hours)
    {
        if (hours is < 1 or > 168)
        {
            return DomainErrors.ValueOutOfRange;
        }

        MealsExpiringHours = hours;
        return Result.Success();
    }

    public Result SetDraftOrderDays(int days)
    {
        if (days is < 1 or > 365)
        {
            return DomainErrors.ValueOutOfRange;
        }

        DraftOrderDays = days;
        return Result.Success();
    }

    public Result SetLineShortDays(int days)
    {
        if (days is < 1 or > 365)
        {
            return DomainErrors.ValueOutOfRange;
        }

        LineShortDays = days;
        return Result.Success();
    }

    public Result SetLineFinishDays(int days)
    {
        if (days is < 1 or > 365)
        {
            return DomainErrors.ValueOutOfRange;
        }

        LineFinishDays = days;
        return Result.Success();
    }

    public void RecordStoreRetirement(DateTime atUtc, Error? failure)
    {
        StoreRetirementAttemptAtUtc = atUtc;
        StoreRetirementFailureCode = failure?.Code;
        StoreRetirementFailureDescription = failure?.Description;
        StoreRetirementFailureArgs = failure?.Args is { Count: > 0 } args ? [.. args] : null;
    }

    /// <summary>The stored failure as an <see cref="Error"/> (status 409), or null.</summary>
    public Error? StoreRetirementFailure() => StoreRetirementFailureCode is null
        ? null
        : Error.Conflict(StoreRetirementFailureCode, StoreRetirementFailureDescription ?? StoreRetirementFailureCode) with
        {
            Args = StoreRetirementFailureArgs,
        };
}
