using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Distributions;

/// <summary>Plan §1. <see cref="Mode"/> is set once at create and is an EF alternate key (R12,
/// owner review) - it is never changed after, because a composite FK from
/// <see cref="Distributions.MealDistributionLine"/> down to <c>(Id, Mode)</c> is what enforces the
/// header/line Mode agreement (K1's migration/config), and EF Core does not allow updating a
/// property that participates in an alternate key at all.</summary>
internal sealed class MealDistribution : Entity, IAuditable, ISeasonStamped
{
    private MealDistribution()
    {
    }

    private MealDistribution(string number, Guid kitchenId, DateOnly date, MealDistributionMode mode, string? recipientNote)
    {
        Number = number;
        KitchenId = kitchenId;
        Date = date;
        Mode = mode;
        RecipientNote = recipientNote;
        Status = DocumentStatus.Draft;
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }

    /// <summary>SE-A1 (N3): the kitchen's Active season when this was created (stamped by
    /// <c>KitchenDbContext</c>); null only for rows the backfill could not place.</summary>
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid seasonId) => SeasonId = seasonId;
    public DateOnly Date { get; private set; }
    public MealDistributionMode Mode { get; private set; }
    public string? RecipientNote { get; private set; }
    public DocumentStatus Status { get; private set; }

    public static Result<MealDistribution> Create(string number, Guid kitchenId, DateOnly date, MealDistributionMode mode, string? recipientNote)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (mode == MealDistributionMode.Bulk)
        {
            if (DomainErrors.Blank(recipientNote))
            {
                return DomainErrors.ValueRequired;
            }

        }

        return new MealDistribution(number, kitchenId, date, mode, recipientNote);
    }

    public Result UpdateHeader(DateOnly date, string? recipientNote)
    {
        if (Mode == MealDistributionMode.Bulk)
        {
            if (DomainErrors.Blank(recipientNote))
            {
                return DomainErrors.ValueRequired;
            }

        }

        Date = date;
        RecipientNote = recipientNote;

        return Result.Success();
    }

    public void Confirm() => Status = DocumentStatus.Confirmed;

    /// <summary>D-KIT-19: Draft only - the handler checks the status before calling.</summary>
    public void Cancel() => Status = DocumentStatus.Cancelled;

    public void MarkLinesChanged() => Touch();
}
