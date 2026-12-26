using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Funds;

internal sealed class GetFundDocumentsValidator : AbstractValidator<GetFundDocumentsQuery>
{
    public GetFundDocumentsValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("تاريخ البداية يجب أن يكون قبل تاريخ النهاية.");
    }
}

/// <summary>
/// Finance.Transactions.View. The documents of one fund in scope (else 404), with what each did to THIS fund. A document is the
/// fund's when either of its sides is, so all of them are in the caller's scope; the names come from the register's own map, and an
/// account or a fund outside the scope is not named.
/// <para>
/// A starting balance has no document, so it is not here: the fund's balance = its starting balances + Σ <c>Effect</c>.
/// </para>
/// </summary>
internal sealed class GetFundDocumentsHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IFamilyDirectory families)
    : IQueryHandler<GetFundDocumentsQuery, IReadOnlyList<FundDocumentRow>>
{
    public async Task<Result<IReadOnlyList<FundDocumentRow>>> HandleAsync(GetFundDocumentsQuery query, CancellationToken ct = default)
    {
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, query.FundId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<FundDocumentRow>>(scope.Error);
        }

        IQueryable<FinancialTransaction> documents = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(x => x.FundId == query.FundId || x.ToFundId == query.FundId)
            .Where(x => query.From == null || x.Date >= query.From)
            .Where(x => query.To == null || x.Date <= query.To);
        Result<IQueryable<FinancialTransaction>> searched =
            await TransactionSearch.ApplyAsync(db, fundContext, suppliers, families, documents, query.Search, ct);
        if (searched.IsFailure)
        {
            return Result.Failure<IReadOnlyList<FundDocumentRow>>(searched.Error);
        }

        PagedList<FinancialTransaction> page = await searched.Value!
            .OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .ToPagedListAsync(query.Page, query.PageSize, ct);

        Guid[] ids = [.. page.Select(t => t.Id)];
        Dictionary<Guid, decimal> effects = await db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.FundId == query.FundId && e.TransactionId != null && ids.Contains(e.TransactionId.Value))
            .GroupBy(e => e.TransactionId!.Value)
            .Select(g => new { Id = g.Key, Amount = g.Sum(e => e.Amount) })
            .ToDictionaryAsync(x => x.Id, x => x.Amount, ct);

        Guid[] otherFundIds = [.. page.Select(t => OtherFund(t, query.FundId)).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> otherFunds = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
            .Where(f => otherFundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);

        IReadOnlyList<TransactionSummary> rows = await TransactionMap.SummariesAsync(db, fundContext, page, suppliers, families, ct);
        return Result.Success<IReadOnlyList<FundDocumentRow>>(new PagedList<FundDocumentRow>([.. page.Zip(rows, (t, r) => new FundDocumentRow(
            t.Id, t.Number, r.Type, r.Status, t.Date, t.Amount,
            t.Status == TransactionStatus.Approved ? effects.GetValueOrDefault(t.Id) : null,
            r.AccountNameAr ?? r.FromAccountNameAr, r.ToAccountNameAr, r.CategoryNameAr, r.CounterpartyNameAr, t.Notes,
            r.Source, t.NeedsReview,
            OtherFund(t, query.FundId) is Guid other ? otherFunds.GetValueOrDefault(other) : null))], page.TotalCount));
    }

    /// <summary>The other side of a transfer between two funds, or of the reversal of one; null for everything else.</summary>
    private static Guid? OtherFund(FinancialTransaction t, Guid fundId) =>
        t.ToFundId is not Guid to || to == t.FundId ? null : to == fundId ? t.FundId : to;
}
