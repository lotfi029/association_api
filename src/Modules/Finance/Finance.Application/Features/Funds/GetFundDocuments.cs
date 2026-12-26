using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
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

        string? pattern = LikePattern.Contains(query.Search);
        PagedList<FinancialTransaction> page = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(x => x.FundId == query.FundId || x.ToFundId == query.FundId)
            .Where(x => query.From == null || x.Date >= query.From)
            .Where(x => query.To == null || x.Date <= query.To)
            .Where(x => pattern == null || EF.Functions.ILike(x.Number, pattern, LikePattern.EscapeChar)
                || x.Reference != null && EF.Functions.ILike(x.Reference, pattern, LikePattern.EscapeChar)
                || x.Notes != null && EF.Functions.ILike(x.Notes, pattern, LikePattern.EscapeChar))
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

        Dictionary<Guid, string?> sources = await FundDocumentSources.OfAsync(db, fundContext, page, ct);
        IReadOnlyList<TransactionSummary> rows = await TransactionMap.SummariesAsync(db, fundContext, page, suppliers, families, ct);
        return Result.Success<IReadOnlyList<FundDocumentRow>>(new PagedList<FundDocumentRow>([.. page.Zip(rows, (t, r) => new FundDocumentRow(
            t.Id, t.Number, r.Type, r.Status, t.Date, t.Amount,
            t.Status == TransactionStatus.Approved ? effects.GetValueOrDefault(t.Id) : null,
            r.AccountNameAr ?? r.FromAccountNameAr, r.ToAccountNameAr, r.CategoryNameAr, r.CounterpartyNameAr, t.Notes,
            sources[t.Id], t.NeedsReview,
            OtherFund(t, query.FundId) is Guid other ? otherFunds.GetValueOrDefault(other) : null))], page.TotalCount));
    }

    /// <summary>The other side of a transfer between two funds, or of the reversal of one; null for everything else.</summary>
    private static Guid? OtherFund(FinancialTransaction t, Guid fundId) =>
        t.ToFundId is not Guid to || to == t.FundId ? null : to == fundId ? t.FundId : to;
}

/// <summary>«المصدر» of a page of documents, read from the links each one carries: two queries. The names are those of
/// association_docs#136, which stores the source on the document; once it is here, this gives way to the stored one. A reversal
/// has its original's. A vendor receipt or purchase return is null: only Inventory knows whether it is the store's or the
/// kitchen's, and its fund doesn't say.</summary>
internal static class FundDocumentSources
{
    public static async Task<Dictionary<Guid, string?>> OfAsync(
        FinanceDbContext db, IFundContext fundContext, IReadOnlyList<FinancialTransaction> page, CancellationToken ct)
    {
        Guid[] originalIds = [.. page.Select(t => t.ReversesTransactionId).OfType<Guid>()];
        Dictionary<Guid, FinancialTransaction> originals = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => originalIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        Guid[] ids = [.. page.Select(t => t.ReversesTransactionId ?? t.Id).Distinct()];
        HashSet<Guid> forNeeds = [.. await db.TransactionNeeds.AsNoTracking()
            .Where(n => ids.Contains(n.TransactionId)).Select(n => n.TransactionId).Distinct().ToListAsync(ct)];

        return page.ToDictionary(t => t.Id, t => Of(t.ReversesTransactionId is Guid o ? originals.GetValueOrDefault(o) ?? t : t));

        string? Of(FinancialTransaction t) =>
            t.LoanId is not null ? "Loans"
            : t.IsSponsorshipDocument ? "Sponsorships"
            : t.IsKitchenCost ? "Kitchen"
            : forNeeds.Contains(t.Id) ? "Needs"
            : t.SourceReceiptId is not null ? null
            : "Manual";
    }
}
