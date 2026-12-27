using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

/// <summary>
/// What a reversal request is refused for at once. Read only, takes no lock: <see cref="ReversalDraft"/> asks it under the
/// original's row lock, and the document's read (<c>reverseBlocked</c>) asks it without one, so both give the same reason. The
/// approval re-checks the loan rules under the locks, so those are early answers, not the guarantee:
/// <list type="bullet">
/// <item>either fund of the document is out of the caller's scope - 404;</item>
/// <item>a payment the general fund completed, to a caller without that fund - 403 <c>Finance.ReverseNeedsGeneralFund</c>; the transfer
/// that completed it - 409 <c>Finance.FundTransferLinked</c>: it goes back with the payment;</item>
/// <item>D-FIN-13: a reversal - 409 <c>Finance.CannotReverseReversal</c>; a document that is not posted - 409
/// <c>Finance.InvalidTransition</c>; one already reversed or with a live reversal - 409 <c>Finance.AlreadyReversed</c>;</item>
/// <item>D-8: a loan payout with live collections - 409 <c>Loan.HasCollections</c> (reverse the collections first);</item>
/// <item>R2-FIX-1 (I-4): a loan payout with pending collections - 409 <c>Loan.HasPendingCollections</c>;</item>
/// <item>D-7: a collection of a written-off loan - 409 <c>Loan.NotActive</c> (reverse the write-off first).</item>
/// </list>
/// </summary>
internal static class ReversalRules
{
    public static async Task<Result> CheckAsync(FinanceDbContext db, IFundContext fundContext, FinancialTransaction original, CancellationToken ct)
    {
        if (!fundContext.CanAccess(original.FundId) || original.ToFundId is Guid toFund && !fundContext.CanAccess(toFund))
        {
            return Result.Failure(TransactionErrors.NotFound);
        }

        if (await LinkedTransfers.FundOfAsync(db, original.Id, ct) is Guid restFund && !fundContext.CanAccess(restFund))
        {
            return Result.Failure(TransactionErrors.ReverseNeedsGeneralFund);
        }

        if (original.Type == TransactionType.Reversal)
        {
            return Result.Failure(TransactionErrors.CannotReverseReversal);
        }

        if (original.Status != TransactionStatus.Approved)
        {
            return Result.Failure(TransactionErrors.InvalidTransition);
        }

        if (original.PartOfTransactionId is not null)
        {
            return Result.Failure(TransactionErrors.FundTransferLinked);
        }

        bool liveReversal = original.ReversedByTransactionId is not null
            || await db.FinancialTransactions.AnyAsync(t => t.ReversesTransactionId == original.Id
                && t.Status != TransactionStatus.Rejected && t.Status != TransactionStatus.Cancelled, ct);
        if (liveReversal)
        {
            return Result.Failure(TransactionErrors.AlreadyReversed);
        }

        // RAP (2026-12): the R5 asset-purchase check (409 Asset.PurchaseLinked) left with fixed assets - an expense that
        // once carried an asset reverses like any other.
        if (original.LoanId is Guid loanId)
        {
            var loan = await db.Loans.AsNoTracking().ApplyFundScope(fundContext)
                .Where(l => l.Id == loanId).Select(l => new { l.Status, l.CollectedAmount }).FirstOrDefaultAsync(ct);
            if (loan is null)
            {
                return Result.Failure(LoanErrors.NotFound);
            }

            if (original.Type == TransactionType.Expense && loan.CollectedAmount > 0)
            {
                return Result.Failure(LoanErrors.HasCollections);
            }

            // R2-FIX-1 (I-4): a pending collection would be stranded on a Cancelled loan - cancel or approve it first.
            if (original.Type == TransactionType.Expense && await Loans.LoanLedger.PendingCollectionsAsync(db, fundContext, loanId, null, ct) > 0)
            {
                return Result.Failure(LoanErrors.HasPendingCollections);
            }

            // R2-FIX-2 (F-3): reverse the write-off first, then the collection.
            if (original.Type == TransactionType.Income && loan.Status == LoanStatus.WrittenOff)
            {
                return Result.Failure(LoanErrors.ReverseWriteOffFirst);
            }
        }

        return Result.Success();
    }
}
