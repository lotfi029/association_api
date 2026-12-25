using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

/// <summary>
/// Finance.Transactions.Reverse. «تمت المراجعة»: clears the review flag of a posted document (a kitchen cost or a vendor
/// receipt / return changed after the posting), reversed since or not. No money moves. A transfer needs BOTH funds in scope,
/// as in <see cref="ReversalDraft"/>. A loan collection is reviewed on the loans route (409
/// <c>Finance.ReviewLoanCollection</c>); a document that is not posted is finished or cancelled instead (409
/// <c>Finance.ReviewNotPosted</c>). Idempotent: not flagged → success, nothing written.
/// </summary>
internal sealed class ReviewTransactionHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<ReviewTransactionCommand>
{
    public async Task<Result> HandleAsync(ReviewTransactionCommand command, CancellationToken ct = default)
    {
        await TransactionLock.LockAsync(db, command.Id, ct);
        FinancialTransaction? doc = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == command.Id, ct);
        if (doc is null || !fundContext.CanAccess(doc.FundId) || doc.ToFundId is Guid toFund && !fundContext.CanAccess(toFund))
        {
            return Result.Failure(TransactionErrors.NotFound);
        }

        if (doc.LoanId is not null && doc.Type == TransactionType.Income)
        {
            return Result.Failure(TransactionErrors.ReviewLoanCollection);
        }

        if (doc.Status != TransactionStatus.Approved)
        {
            return Result.Failure(TransactionErrors.ReviewNotPosted);
        }

        if (!doc.NeedsReview)
        {
            return Result.Success();
        }

        doc.ClearNeedsReview();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
