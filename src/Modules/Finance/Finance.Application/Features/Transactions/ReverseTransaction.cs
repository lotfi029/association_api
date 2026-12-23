using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

internal sealed class ReverseTransactionValidator : AbstractValidator<ReverseTransactionCommand>
{
    public ReverseTransactionValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب العكس مطلوب.").MaximumLength(500);
}

/// <summary>
/// Finance.Transactions.Reverse (D-FIN-13, FR-50). On an Approved document, not already reversed and with no live reversal
/// (409 <c>Finance.AlreadyReversed</c>), not itself a reversal (409 <c>Finance.CannotReverseReversal</c>): creates the
/// Reversal - Draft (NOAPP; posted by submit), dated <c>OrganizationCalendar.Today</c> (R11), mirroring the accounts, amount, category and
/// dimensions. Its approval posts the opposite rows (reversing an income that was already spent is then a 409 from the
/// conditional update).
/// <para>
/// <b>R3: creating a reversal is NOT subject to the pending-outflow reservation</b> - a correction must always be
/// recordable; the approval's conditional update is the check. Other submits count a pending reversal's outflow in their
/// own reservation (<see cref="TransactionRules.PendingOutflowAsync"/>).
/// </para>
/// <para>The original row is locked first (R2), so two concurrent reverse requests cannot both see "no reversal yet"; the
/// live-reversal unique index is the backstop.</para>
/// </summary>
internal sealed class ReverseTransactionHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ReverseTransactionCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(ReverseTransactionCommand command, CancellationToken ct = default)
    {
        Result<FinancialTransaction> reversal = await ReversalDraft.CreateAsync(db, fundContext, timeProvider, command.Id, command.Reason, Guid.Parse(currentUser.UserId!), ct);
        return reversal.IsFailure ? Result.Failure<Guid>(reversal.Error) : Result.Success(reversal.Value!.Id);
    }
}

/// <summary>The one way a Draft reversal is made: from the document's own page, and from a need («عكس»), which posts it in the
/// same transaction.</summary>
internal static class ReversalDraft
{
    public static async Task<Result<FinancialTransaction>> CreateAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, Guid id, string reason, Guid caller, CancellationToken ct)
    {
        await TransactionLock.LockAsync(db, id, ct);
        FinancialTransaction? original = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == id, ct);
        if (original is null || !fundContext.CanAccess(original.FundId) || original.ToFundId is Guid toFund && !fundContext.CanAccess(toFund))
        {
            return TransactionErrors.NotFound;
        }

        if (original.Type == TransactionType.Reversal)
        {
            return TransactionErrors.CannotReverseReversal;
        }

        if (original.Status != TransactionStatus.Approved)
        {
            return TransactionErrors.InvalidTransition;
        }

        bool liveReversal = original.ReversedByTransactionId is not null
            || await db.FinancialTransactions.AnyAsync(t => t.ReversesTransactionId == original.Id
                && t.Status != TransactionStatus.Rejected && t.Status != TransactionStatus.Cancelled, ct);
        if (liveReversal)
        {
            return TransactionErrors.AlreadyReversed;
        }

        Result early = await ReversalRules.CheckAsync(db, fundContext, original, ct);
        if (early.IsFailure)
        {
            return early.Error;
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        string number = await DocumentNumbering.NextAsync(db, "rev", "REV", ct);
        Result<FinancialTransaction> reversalResult = FinancialTransaction.NewReversal(
            number, original, OrganizationCalendar.Today(timeProvider), reason.Trim(), caller, now).AddTo(db.FinancialTransactions);
        if (reversalResult.IsFailure)
        {
            return reversalResult.Error;
        }

        FinancialTransaction reversal = reversalResult.Value!;
        await db.SaveChangesAsync(ct);
        return reversal;
    }
}
