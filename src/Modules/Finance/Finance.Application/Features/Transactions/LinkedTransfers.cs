using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Ledger;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

/// <summary>A «تحويل بين الصناديق» posted inside another document's posting, with what it moves.</summary>
internal sealed record LinkedTransfer(FinancialTransaction Document, IReadOnlyList<Posting> Postings);

/// <summary>
/// The transfer that completes a payment from the general fund (association_docs#157): made by the payment's own approval, on its
/// account and date, approved with it and undone with it, never alone (<c>PartOfTransactionId</c>). Nothing here posts: the
/// approval puts these rows and the document's in one <see cref="MoneyLedgerEngine.PostAsync"/> call.
/// </summary>
internal static class LinkedTransfers
{
#pragma warning disable AMS0002 // the transfer posted with a document the caller already fund-scope-checked; its own fund is checked by who asks
    /// <summary>The posted transfer that completes <paramref name="paymentId"/>, or null.</summary>
    private static Task<FinancialTransaction?> OfAsync(FinanceDbContext db, Guid paymentId, CancellationToken ct) =>
        db.FinancialTransactions.FirstOrDefaultAsync(
            t => t.PartOfTransactionId == paymentId && t.Type == TransactionType.FundTransfer && t.Status == TransactionStatus.Approved, ct);

    /// <summary>The fund that transfer took the rest from, or null. Untracked: a reversal locks the row before it reads it.</summary>
    public static Task<Guid?> FundOfAsync(FinanceDbContext db, Guid paymentId, CancellationToken ct) =>
        db.FinancialTransactions
            .Where(t => t.PartOfTransactionId == paymentId && t.Type == TransactionType.FundTransfer && t.Status == TransactionStatus.Approved)
            .Select(t => (Guid?)t.FundId).FirstOrDefaultAsync(ct);
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // writes the general fund's transfer: FundCover decided that the caller may use that fund
    /// <summary>Brings <paramref name="decision"/>'s rest from the general fund, on <paramref name="payment"/>'s account.</summary>
    public static async Task<Result<LinkedTransfer?>> TakeRestAsync(
        FinanceDbContext db, FinancialTransaction payment, FundDecision decision, Guid caller, DateTime nowUtc, CancellationToken ct)
    {
        string number = await DocumentNumbering.NextAsync(db, "ftr", "FTR", ct);
        Result<FinancialTransaction> made = FinancialTransaction.NewFundTransfer(
            number, payment.Date, decision.Rest, payment.AccountId, decision.General!.Id, decision.General.Kind, decision.ToFundId,
            payment.Number, $"الباقي على {payment.Number}", caller, payment.Source).AddTo(db.FinancialTransactions);
        return made.IsFailure
            ? made.Error
            : Join(made.Value!, null, payment, caller, nowUtc, belowZero: decision.GeneralBelowZero);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // as OfAsync; the transfer's own fund is checked below (CanAccess)
    /// <summary>When <paramref name="reversal"/> undoes a payment that took its rest from the general fund: the reversal of that
    /// transfer. Null for any other document.</summary>
    public static async Task<Result<LinkedTransfer?>> ReverseAsync(
        FinanceDbContext db, IFundContext fundContext, FinancialTransaction reversal, FinancialTransaction? original, Guid caller,
        DateTime nowUtc, CancellationToken ct)
    {
        Guid? transferId = original is null ? null
            : await db.FinancialTransactions.Where(t => t.PartOfTransactionId == original.Id && t.Type == TransactionType.FundTransfer)
                .Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
        if (transferId is null)
        {
            return Result.Success<LinkedTransfer?>(null);
        }

        // Its row is locked before it is first read. Nothing else that locks it waits for an account: alone it can't be undone.
        await TransactionLock.LockAsync(db, transferId.Value, ct);
        if (await OfAsync(db, original!.Id, ct) is not { } transfer)
        {
            return Result.Success<LinkedTransfer?>(null);
        }

        if (!fundContext.CanAccess(transfer.FundId))
        {
            return TransactionErrors.ReverseNeedsGeneralFund;
        }

        string number = await DocumentNumbering.NextAsync(db, "rev", "REV", ct);
        Result<FinancialTransaction> made = FinancialTransaction.NewReversal(
            number, transfer, reversal.Date, reversal.ReversalReason!, caller, nowUtc).AddTo(db.FinancialTransactions);
        if (made.IsFailure)
        {
            return made.Error;
        }

        Result<LinkedTransfer?> joined = Join(made.Value!, transfer, reversal, caller, nowUtc, belowZero: false);
        if (joined.IsFailure)
        {
            return joined;
        }

        Result marked = transfer.MarkReversedBy(made.Value!.Id);
        return marked.IsFailure ? marked.Error : joined;
    }
#pragma warning restore AMS0002

    private static Result<LinkedTransfer?> Join(
        FinancialTransaction transfer, FinancialTransaction? original, FinancialTransaction to, Guid caller, DateTime nowUtc, bool belowZero)
    {
        Result step = transfer.JoinTo(to.Id);
        step = step.IsFailure ? step : transfer.Submit(caller, nowUtc);
        step = step.IsFailure ? step : transfer.Approve(caller, nowUtc);
        step = step.IsFailure || !belowZero ? step : transfer.ConfirmBelowZero(caller);
        return step.IsFailure ? step.Error : new LinkedTransfer(transfer, TransactionPostings.For(transfer, original));
    }
}
