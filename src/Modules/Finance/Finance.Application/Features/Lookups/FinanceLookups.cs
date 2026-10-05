using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Lookups;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Lookups;

/// <summary>The account picker: active accounts of active funds in scope (D-FIN-19), optionally one fund / one type /
/// a search on the number or the name (<c>LikePattern</c>, the B1 escaping helper). At most 50 rows.</summary>
internal sealed class GetAccountLookupHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetAccountLookupQuery, IReadOnlyList<AccountLookupItem>>
{
    public async Task<Result<IReadOnlyList<AccountLookupItem>>> HandleAsync(GetAccountLookupQuery query, CancellationToken ct = default)
    {
        AccountType? type = null;
        if (query.Type is not null)
        {
            if (!EnumInput.TryParseDefined(query.Type, out AccountType parsed))
            {
                return Result.Failure<IReadOnlyList<AccountLookupItem>>(FinanceErrors.AccountTypeInvalid);
            }

            type = parsed;
        }

        string? pattern = LikePattern.Contains(query.Search);
        var rows = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.IsActive)
            .Where(a => query.FundId == null || a.FundId == query.FundId)
            .Where(a => type == null || a.Type == type)
            .Where(a => pattern == null
                || EF.Functions.ILike(a.Number, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(a.NameAr, pattern, LikePattern.EscapeChar))
            .Join(db.Funds.Where(f => f.IsActive), a => a.FundId, f => f.Id, (a, f) => new { a, f.NameAr, f.Kind })
            .OrderBy(x => x.Kind).ThenBy(x => x.a.Number)
            .Take(50)
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<AccountLookupItem>>([.. rows.Select(x => new AccountLookupItem(
            x.a.Id, x.a.Number, x.a.NameAr, x.a.Type.ToString(), x.a.FundId, x.NameAr, x.Kind.ToString(), x.a.Balance))]);
    }
}

/// <summary>The category picker: active categories, optionally one direction, and - given a fund in scope - only those whose
/// <c>AppliesTo</c> is AnyFund or that fund's kind (the same rule submit enforces, plan §2).</summary>
internal sealed class GetCategoryLookupHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetCategoryLookupQuery, IReadOnlyList<CategoryLookupItem>>
{
    public async Task<Result<IReadOnlyList<CategoryLookupItem>>> HandleAsync(GetCategoryLookupQuery query, CancellationToken ct = default)
    {
        CategoryDirection? direction = null;
        if (query.Direction is not null)
        {
            if (!EnumInput.TryParseDefined(query.Direction, out CategoryDirection d))
            {
                return Result.Failure<IReadOnlyList<CategoryLookupItem>>(FinanceErrors.CategoryDirectionInvalid);
            }

            direction = d;
        }

        CategoryAppliesTo[]? allowed = null;
        if (query.FundId is Guid fundId)
        {
            FundKind? kind = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
                .Where(f => f.Id == fundId).Select(f => (FundKind?)f.Kind).FirstOrDefaultAsync(ct);
            if (kind is null)
            {
                return Result.Failure<IReadOnlyList<CategoryLookupItem>>(FinanceErrors.FundNotFound);
            }

            allowed = CategoryRules.AppliesToFor(kind.Value) is CategoryAppliesTo own ? [CategoryAppliesTo.AnyFund, own] : [CategoryAppliesTo.AnyFund];
        }

        List<TransactionCategory> rows = await db.TransactionCategories.AsNoTracking()
            .Where(c => c.IsActive)
            .Where(c => direction == null || c.Direction == direction)
            .Where(c => allowed == null || allowed.Contains(c.AppliesTo))
            .OrderBy(c => c.Direction).ThenBy(c => c.NameAr)
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<CategoryLookupItem>>([.. rows.Select(c =>
            new CategoryLookupItem(c.Id, c.Code, c.NameAr, c.Direction.ToString(), c.AppliesTo.ToString(), c.ParentId))]);
    }
}

/// <summary>The category-to-fund rule, one place: a category applies to AnyFund, or to the fund kind it names (an Other
/// fund takes AnyFund categories only). Rev. 2 (A2): a Loan category fits only the loan fund; AnyFund categories still fit it.</summary>
internal static class CategoryRules
{
    public static CategoryAppliesTo? AppliesToFor(FundKind kind) => kind switch
    {
        FundKind.General => CategoryAppliesTo.General,
        FundKind.Kitchen => CategoryAppliesTo.Kitchen,
        FundKind.Loan => CategoryAppliesTo.Loan,
        _ => null,
    };

    public static bool Fits(CategoryAppliesTo appliesTo, FundKind kind) =>
        appliesTo == CategoryAppliesTo.AnyFund || appliesTo == AppliesToFor(kind);
}
