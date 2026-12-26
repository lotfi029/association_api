using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using Finance.Contracts;
using Finance.Contracts.Reconciliations;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Reconciliations;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Reconciliations;

internal sealed class GetReconciliationsValidator : AbstractValidator<GetReconciliationsQuery>
{
    public GetReconciliationsValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 200);
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out ReconciliationStatus _)).WithMessage("حالة الجرد أو المطابقة غير معروفة.");
    }
}

/// <summary>Finance.Reconciliation.View - <c>GET /api/finance/reconciliations?accountId&amp;status&amp;page&amp;size</c>, in fund
/// scope, newest as-of date first.</summary>
internal sealed class GetReconciliationsHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser) : IQueryHandler<GetReconciliationsQuery, ReconciliationPage>
{
    public async Task<Result<ReconciliationPage>> HandleAsync(GetReconciliationsQuery query, CancellationToken ct = default)
    {
        ReconciliationStatus? status = query.Status is null ? null : EnumInput.TryParseDefined(query.Status, out ReconciliationStatus s) ? s : null;
        IQueryable<Reconciliation> rows = db.Reconciliations.AsNoTracking().ApplyFundScope(fundContext)
            .WhereCreatedByMe(query.CreatedByMe, currentUser, r => r.PreparedBy)
            .Where(r => query.AccountId == null || r.AccountId == query.AccountId)
            .Where(r => status == null || r.Status == status);
        int total = await rows.CountAsync(ct);
        var page = await rows
            .OrderByDescending(r => r.AsOfDate).ThenByDescending(r => r.Number)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Join(db.FinancialAccounts, r => r.AccountId, a => a.Id, (r, a) => new { r, a.Number, a.NameAr })
            .ToListAsync(ct);
        return Result.Success(new ReconciliationPage(
            [.. page.Select(x => new ReconciliationSummary(
                x.r.Id, x.r.Number, x.r.AccountId, x.Number, x.NameAr, x.r.FundId, x.r.Kind.ToString(), x.r.AsOfDate, x.r.Status.ToString(),
                x.r.SystemBalance, x.r.CountedBalance, x.r.StatementBalance, x.r.Difference, x.r.AdjustmentTransactionId, x.r.CreatedAtUtc,
                x.r.PreparedBy))],
            total, query.Page, query.PageSize));
    }
}

/// <summary>Finance.Reconciliation.View - <c>GET /{id}</c>: the stored snapshot plus a live preview
/// (<see cref="ReconciliationSnapshot"/>), the count lines and the cleared ledger rows. 404 outside fund scope.</summary>
internal sealed class GetReconciliationHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetReconciliationQuery, ReconciliationDetail>
{
    public async Task<Result<ReconciliationDetail>> HandleAsync(GetReconciliationQuery query, CancellationToken ct = default)
    {
        Reconciliation? r = await db.Reconciliations.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(x => x.Id == query.Id, ct);
        if (r is null)
        {
            return Result.Failure<ReconciliationDetail>(ReconciliationErrors.NotFound);
        }

        var account = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.Id == r.AccountId).Select(a => new { a.Number, a.NameAr, a.Type }).FirstAsync(ct);
        List<CashCountLine> lines = await db.CashCountLines.AsNoTracking().Where(l => l.ReconciliationId == r.Id).OrderByDescending(l => l.Denomination).ToListAsync(ct);
        List<Guid> cleared = await db.ReconciliationItems.AsNoTracking().Where(i => i.ReconciliationId == r.Id).Select(i => i.LedgerEntryId).ToListAsync(ct);
        string? adjustmentNumber = r.AdjustmentTransactionId is Guid adj
            ? await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext).Where(t => t.Id == adj).Select(t => t.Number).FirstOrDefaultAsync(ct)
            : null;
        ReconciliationFigures preview = await ReconciliationSnapshot.ComputeAsync(db, r, ct);

        return Result.Success(new ReconciliationDetail(
            r.Id, r.Number, r.AccountId, account.Number, account.NameAr, account.Type.ToString(), r.FundId, r.Kind.ToString(), r.AsOfDate,
            r.Status.ToString(), r.SystemBalance, r.CountedBalance, r.StatementBalance, r.OutstandingIn, r.OutstandingOut, r.Difference,
            r.Reason, r.Notes, r.AdjustmentTransactionId, adjustmentNumber, r.PreparedBy, r.SubmittedBy, r.SubmittedAtUtc, r.ApprovedBy,
            r.ApprovedAtUtc, r.CancelledBy, r.CancelledAtUtc, r.CancelReason,
            [.. lines.Select(l => new CashCountLineItem(l.Denomination, l.Count, l.Total))], cleared,
            preview.SystemBalance, preview.OutstandingIn, preview.OutstandingOut, preview.Difference));
    }
}

/// <summary>Finance.Reconciliation.View - <c>GET /{id}/candidates</c>: a bank reconciliation's candidate ledger rows (see
/// <see cref="ReconciliationSnapshot"/>), oldest first, each flagged when this reconciliation has cleared it. They are
/// every fund's movements on the account; one whose document the caller may not see has no number and no link
/// (<c>OtherFund</c>). A cash count has none (409 <c>WrongKind</c>).</summary>
internal sealed class GetReconciliationCandidatesHandler(FinanceDbContext db, IFundContext fundContext)
    : IQueryHandler<GetReconciliationCandidatesQuery, IReadOnlyList<ReconciliationCandidate>>
{
    public async Task<Result<IReadOnlyList<ReconciliationCandidate>>> HandleAsync(GetReconciliationCandidatesQuery query, CancellationToken ct = default)
    {
        Reconciliation? r = await db.Reconciliations.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(x => x.Id == query.Id, ct);
        if (r is null)
        {
            return Result.Failure<IReadOnlyList<ReconciliationCandidate>>(ReconciliationErrors.NotFound);
        }

        if (r.Kind != ReconciliationKind.BankStatement)
        {
            return Result.Failure<IReadOnlyList<ReconciliationCandidate>>(ReconciliationErrors.WrongKind);
        }

        IQueryable<Guid> elsewhere = ReconciliationSnapshot.ClearedElsewhere(db, r.Id);
        IQueryable<Guid> mine = db.ReconciliationItems.Where(i => i.ReconciliationId == r.Id).Select(i => i.LedgerEntryId);
        IQueryable<FinancialTransaction> documents = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext);
        var rows = await WholeAccount.Ledger(db, r.AccountId)
            .Where(e => e.Date <= r.AsOfDate && e.EntryType != LedgerEntryType.Opening && !elsewhere.Contains(e.Id))
            .OrderBy(e => e.Date).ThenBy(e => e.PostedAtUtc).ThenBy(e => e.Id)
            .Select(e => new
            {
                e.Id,
                e.Date,
                e.Amount,
                e.EntryType,
                e.TransactionId,
                Number = documents.Where(t => t.Id == e.TransactionId).Select(t => t.Number).FirstOrDefault(),
                Cleared = mine.Contains(e.Id),
            })
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6 (FIN-F6): no silent 2000 cap - the whole list unpaged, a page when asked
        return Result.Success<IReadOnlyList<ReconciliationCandidate>>(
            new PagedList<ReconciliationCandidate>([.. rows.Select(x => new ReconciliationCandidate(
                x.Id, x.Date, x.Amount, x.EntryType.ToString(), x.Number is null ? null : x.TransactionId, x.Number, x.Cleared, x.Number is null))], rows.TotalCount));
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetReconciliationCandidatesPagingValidator : AbstractValidator<GetReconciliationCandidatesQuery>
{
    public GetReconciliationCandidatesPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
