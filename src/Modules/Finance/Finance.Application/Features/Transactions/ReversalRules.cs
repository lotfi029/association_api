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
/// Rev. 2: what a reversal request is refused for at once (the approval re-checks the loan rules under the locks, so these
/// are early answers, not the guarantee):
/// <list type="bullet">
/// <item>D-8: a loan payout with live collections - 409 <c>Loan.HasCollections</c> (reverse the collections first);</item>
/// <item>R2-FIX-1 (I-4): a loan payout with pending collections - 409 <c>Loan.HasPendingCollections</c>;</item>
/// <item>D-7: a collection of a written-off loan - 409 <c>Loan.NotActive</c> (reverse the write-off first).</item>
/// </list>
/// </summary>
internal static class ReversalRules
{
    public static async Task<Result> CheckAsync(FinanceDbContext db, IFundContext fundContext, FinancialTransaction original, CancellationToken ct)
    {
        // R5: a purchase an asset is built on is reversed only after the asset is removed (DELETE /assets/{id}).
        if (original.Type == TransactionType.Expense
            && await db.FixedAssets.AsNoTracking().ApplyFundScope(fundContext).AnyAsync(a => a.IsActive && a.PurchaseTransactionId == original.Id, ct))
        {
            return Result.Failure(AssetErrors.PurchaseLinked);
        }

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
