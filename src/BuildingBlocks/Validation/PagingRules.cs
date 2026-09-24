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

    public static void ApplyPagingRules<T>(
        this AbstractValidator<T> validator, Expression<Func<T, int>> pageSelector, Expression<Func<T, int>> pageSizeSelector)
    {
        validator.RuleFor(pageSelector).GreaterThanOrEqualTo(0);
        validator.RuleFor(pageSizeSelector).InclusiveBetween(1, MaxPageSize);
    }
}
