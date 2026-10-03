using System.Linq.Expressions;
using FluentValidation;

namespace BuildingBlocks.Validation;

/// <summary>
/// INV-FIX-4/H1. A shared page/pageSize rule pair for every list/report query, HR or Inventory -
/// before this, an Inventory report query with no validator at all (most of them) accepted a
/// negative page or an unbounded page size straight through to a <c>Skip</c>/<c>Take</c> pair,
/// with no upper bound protecting the database from a caller asking for everything at once.
/// </summary>
public static class PagingRules
{
    public const int MaxPageSize = 200;

    /// <summary>INV-FIX-5/H6. The relaxed cap for a caller who both asked to export AND holds
    /// <c>Inventory.Reports.Export</c> - checked by the endpoint before the query even reaches
    /// this validator, so a caller reaching this rule with <c>Export</c> true has already been
    /// authorized for it.</summary>
    public const int MaxExportPageSize = 5000;

    /// <summary>INV-FIX-7/R14. The largest `Page` value that can never make `page * pageSize`
    /// overflow `int` for ANY valid page size up to <see cref="MaxExportPageSize"/> (the largest
    /// any caller can ever pass) - every list/report handler composes `Skip(page * pageSize)`
    /// directly, and an overflowed negative offset reaches Postgres as a real, predicted 500
    /// rather than a validation 400.</summary>
    public const int MaxPage = int.MaxValue / MaxExportPageSize;

    public static void ApplyPagingRules<T>(
        this AbstractValidator<T> validator, Expression<Func<T, int>> pageSelector, Expression<Func<T, int>> pageSizeSelector)
    {
        validator.RuleFor(pageSelector).InclusiveBetween(0, MaxPage);
        validator.RuleFor(pageSizeSelector).InclusiveBetween(1, MaxPageSize);
    }

    /// <summary>INV-FIX-5/H6: the same rule pair as <see cref="ApplyPagingRules{T}(AbstractValidator{T}, Expression{Func{T, int}}, Expression{Func{T, int}})"/>,
    /// except <paramref name="pageSizeSelector"/>'s upper bound rises to <see cref="MaxExportPageSize"/>
    /// when <paramref name="exportSelector"/> is true for that instance.</summary>
    /// <summary>RV6 (review decision 5): the optional page pair - absent means the whole list; present, a 0-based
    /// page and a size of 1..<see cref="BuildingBlocks.Pagination.OptionalPaging.MaxPageSize"/> (500).</summary>
    public static void ApplyOptionalPagingRules<T>(
        this AbstractValidator<T> validator, Func<T, int?> pageSelector, Func<T, int?> pageSizeSelector)
    {
        validator.RuleFor(x => x).Must(x => pageSelector(x) is null or >= 0 and <= MaxPage)
            .WithName("Page").WithMessage($"رقم الصفحة يجب أن يكون بين 0 و{MaxPage}.");
        validator.RuleFor(x => x).Must(x => pageSizeSelector(x) is null or >= 1 and <= Pagination.OptionalPaging.MaxPageSize)
            .WithName("PageSize").WithMessage($"حجم الصفحة يجب أن يكون بين 1 و{Pagination.OptionalPaging.MaxPageSize}.");
    }

    public static void ApplyExportAwarePagingRules<T>(
        this AbstractValidator<T> validator, Func<T, int> pageSelector, Func<T, int> pageSizeSelector, Func<T, bool> exportSelector)
    {
        validator.RuleFor(x => x).Must(x => pageSelector(x) is >= 0 and <= MaxPage)
            .WithName("Page").WithMessage($"'Page' must be between '0' and '{MaxPage}'.");

        validator.RuleFor(x => x).Must(x =>
        {
            int max = exportSelector(x) ? MaxExportPageSize : MaxPageSize;
            int size = pageSizeSelector(x);
            return size >= 1 && size <= max;
        }).WithName("PageSize").WithMessage($"'Page Size' must be between 1 and {MaxPageSize} (or up to {MaxExportPageSize} when Export is true).");
    }
}
