using Beneficiaries.Contracts;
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
using Suppliers.Contracts;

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
/// <para>With <c>Post</c> («عكس» in one step) the caller also needs Finance.Transactions.Submit (403
/// <c>Finance.SubmitRequired</c>), and the reversal is posted in the same transaction through <see cref="TransactionSubmit"/> -
/// so a refused posting leaves no Draft reversal behind.</para>
/// </summary>
internal sealed class ReverseTransactionHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IFamilyDirectory families)
    : ICommandHandler<ReverseTransactionCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(ReverseTransactionCommand command, CancellationToken ct = default)
    {
        if (command.Post && !currentUser.HasPermission(FinancePermissions.Transactions.Submit))
        {
            return TransactionErrors.SubmitRequired;
        }

        var caller = Guid.Parse(currentUser.UserId!);
        Result<FinancialTransaction> made = await ReversalDraft.CreateAsync(db, fundContext, timeProvider, command.Id, command.Reason, caller, ct);
        if (made.IsFailure)
        {
            return made.Error;
        }

        FinancialTransaction reversal = made.Value!;
        if (command.Post)
        {
            await TransactionLock.LockAsync(db, reversal.Id, ct);
            Result posted = await TransactionSubmit.SubmitAndPostAsync(db, fundContext, timeProvider, suppliers, families, reversal, caller, new FundConsentBudget(command.Consent), ct);
            if (posted.IsFailure)
            {
                return posted.Error;
            }

            await db.SaveChangesAsync(ct);
        }

        return reversal.Id;
    }
}

/// <summary>The one way a Draft reversal is made: from the document's own page and from a need («عكس»). Either may post it in
/// the same transaction.</summary>
internal static class ReversalDraft
{
    public static async Task<Result<FinancialTransaction>> CreateAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, Guid id, string reason, Guid caller, CancellationToken ct)
    {
        await TransactionLock.LockAsync(db, id, ct);
        FinancialTransaction? original = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == id, ct);
        if (original is null)
        {
            return TransactionErrors.NotFound;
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
