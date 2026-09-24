using FluentValidation;

namespace BuildingBlocks.Validation;

/// <summary>
/// INV-FIX-4/B7. A shared "is this date range sane" rule pair for every report query that takes an
/// optional <c>FromDate</c>/<c>ToDate</c> window - before this, none of them rejected a backwards
/// range (<c>toDate</c> before <c>fromDate</c>) or a year far enough in the future to be a typo
/// rather than a real report bound.
/// </summary>
public static class DateRangeRules
{
    public const int MaxYear = 2100;

    public static void ApplyDateRangeRules<T>(this AbstractValidator<T> validator, Func<T, DateOnly?> fromSelector, Func<T, DateOnly?> toSelector)
    {
        validator.RuleFor(x => x)
            .Must(x => fromSelector(x) is not { Year: > MaxYear })
            .WithName("FromDate")
            .WithMessage($"'From Date' must not be after year {MaxYear}.");

        validator.RuleFor(x => x)
            .Must(x => toSelector(x) is not { Year: > MaxYear })
            .WithName("ToDate")
            .WithMessage($"'To Date' must not be after year {MaxYear}.");

        validator.RuleFor(x => x)
            .Must(x => fromSelector(x) is null || toSelector(x) is null || toSelector(x) >= fromSelector(x))
            .WithName("ToDate")
            .WithMessage("'To Date' must not be before 'From Date'.");
    }
}
