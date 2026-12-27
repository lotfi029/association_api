using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Needs;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Needs;

internal sealed class UndoNeedExpenseValidator : AbstractValidator<UndoNeedExpenseCommand>
{
    public UndoNeedExpenseValidator()
    {
        RuleFor(c => c.NeedId).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().When(c => !c.Preview).WithMessage("سبب العكس مطلوب.").MaximumLength(500);
    }
}

/// <summary>
/// Finance.Transactions.Reverse. «عكس» from a need: makes the reversal of the need's posted expense and, for a caller who may
/// also post (Finance.Transactions.Submit), posts it in the same transaction - so a refused posting leaves no Draft reversal
/// behind. Without Submit the Draft waits for someone who may post it (<see cref="NeedUndoResult.Finishes"/> false). A Draft
/// reversal already waiting is posted instead of refused; it keeps the reason it was made with. Every need of the expense is
/// reversed by the posting's own event (<see cref="TransactionApproval"/>).
/// </summary>
internal sealed class UndoNeedExpenseHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers,
    IFamilyDirectory families, INeedDirectory directory) : ICommandHandler<UndoNeedExpenseCommand, NeedUndoResult>
{
    public async Task<Result<NeedUndoResult>> HandleAsync(UndoNeedExpenseCommand command, CancellationToken ct = default)
    {
        if (!user.HasPermission(BeneficiariesPermissions.Beneficiaries.View) && !user.HasPermission(BeneficiariesPermissions.Needs.ViewMoney))
        {
            return NeedExpenseErrors.BeneficiariesViewRequired;
        }

        bool health = NeedExpenseUnitHandler.CanSeeHealth(user);
        NeedRef? need = (await directory.GetAsync([command.NeedId], health, ct)).FirstOrDefault();
        if (need is null || need.Kind != NeedKindNames.Finance)
        {
            return NeedExpenseErrors.NotFound;
        }

        NeedExpenseLink? link = (await NeedExpenseLinks.ForNeedsAsync(db, [need.Id], ct))
            .FirstOrDefault(l => l.Status == TransactionStatus.Approved && !l.Reversed);
        if (link is null)
        {
            return TransactionErrors.InvalidTransition;
        }

        if (!await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext).AnyAsync(t => t.Id == link.TransactionId, ct))
        {
            return TransactionErrors.NotFound;
        }

        if (!command.Preview)
        {
            await TransactionLock.LockAsync(db, link.TransactionId, ct);
        }

        FinancialTransaction? waiting = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(
            t => t.ReversesTransactionId == link.TransactionId && (t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval), ct);
        List<Guid> needIds = await db.TransactionNeeds.AsNoTracking().Where(n => n.TransactionId == link.TransactionId)
            .Select(n => n.NeedId).Distinct().ToListAsync(ct);
        bool posts = user.HasPermission(FinancePermissions.Transactions.Submit);
        var result = new NeedUndoResult(
            [new NeedUndoDocument(NeedDocTypes.Expense, link.TransactionId, link.Number)],
            NeedUndoNeeds.Of(needIds, await directory.GetAsync(needIds, health, ct)), posts, waiting?.Number);
        if (command.Preview)
        {
            return result;
        }

        var caller = Guid.Parse(user.UserId!);
        if (waiting is null)
        {
            Result<FinancialTransaction> made = await ReversalDraft.CreateAsync(db, fundContext, time, link.TransactionId, command.Reason, caller, ct);
            if (made.IsFailure)
            {
                return made.Error;
            }

            waiting = made.Value!;
        }
        else if (!posts)
        {
            return TransactionErrors.AlreadyReversed;
        }

        if (posts)
        {
            await TransactionLock.LockAsync(db, waiting.Id, ct);
            Result posted = await TransactionSubmit.SubmitAndPostAsync(db, fundContext, time, suppliers, families, waiting, caller,
                new FundConsentBudget(command.Consent is { } c ? new FundConsent(c.Missing, c.FromGeneral, c.GeneralBelowZero) : null), ct);
            if (posted.IsFailure)
            {
                return posted.Error;
            }

            await db.SaveChangesAsync(ct);
        }

        return result with { WaitingNumber = waiting.Number };
    }
}
