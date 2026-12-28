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
using SharedKernel;

namespace Finance.Application.Features.Transactions;

internal sealed class CreateFundTransferValidator : AbstractValidator<CreateFundTransferCommand>
{
    public CreateFundTransferValidator()
    {
        TransactionInput.DraftAmount(this, c => c.Amount);
        TransactionInput.Texts(this, _ => null, c => c.Reference, c => c.Notes);
        RuleFor(c => c.FundId).NotEmpty().WithMessage("اختر الصندوق الذي يخرج منه المال.");
        RuleFor(c => c.ToFundId).NotEmpty().WithMessage("اختر الصندوق الذي يدخله المال.");
    }
}

/// <summary>What a «تحويل بين الصناديق» must satisfy: a date that is not in the future, an active account, and two different active
/// funds in scope. Whether the giving fund has enough is the posting's question (<see cref="FundCover"/>).</summary>
internal static class FundTransferRules
{
    /// <returns>The giving fund.</returns>
    public static async Task<Result<DocumentPlace>> CheckAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, DateOnly date, Guid? accountId, Guid fundId, Guid toFundId,
        bool complete, CancellationToken ct)
    {
        if (date > OrganizationCalendar.Today(timeProvider))
        {
            return FinanceErrors.FutureDate;
        }

        if (fundId == toFundId)
        {
            return TransactionErrors.SameFund;
        }

        if (accountId is Guid id)
        {
            Result<ResolvedAccount> account = await TransactionRules.ResolveAccountAsync(db, fundContext, id, ct);
            if (account.IsFailure)
            {
                return account.Error;
            }

            if (!account.Value!.IsActive)
            {
                return FinanceErrors.AccountInactive;
            }
        }
        else if (complete)
        {
            return TransactionErrors.AccountRequired;
        }

        Result<DocumentPlace> to = await TransactionRules.PlaceAsync(db, fundContext, toFundId, ct);
        return to.IsFailure ? to : await TransactionRules.PlaceAsync(db, fundContext, fundId, ct);
    }
}

/// <summary>Finance.Transactions.Create. A Draft transfer between two funds, numbered <c>FTR_</c>. Its posting writes FundOut and
/// FundIn on one account, so the account's balance stays as it was; it is never income or expense.</summary>
internal sealed class CreateFundTransferHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateFundTransferCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateFundTransferCommand command, CancellationToken ct = default)
    {
        Result<DocumentPlace> checkd = await FundTransferRules.CheckAsync(
            db, fundContext, timeProvider, command.Date, command.AccountId, command.FundId, command.ToFundId, complete: false, ct);
        if (checkd.IsFailure)
        {
            return checkd.Error;
        }

        foreach (Guid fundId in new[] { command.FundId, command.ToFundId })
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return scope.Error;
            }
        }

        string number = await DocumentNumbering.NextAsync(db, "ftr", "FTR", ct);
        Result<FinancialTransaction> transfer = FinancialTransaction.NewFundTransfer(
            number, command.Date, command.Amount, command.AccountId, checkd.Value!.FundId, checkd.Value!.FundKind, command.ToFundId,
            command.Reference, command.Notes, Guid.Parse(currentUser.UserId!), TransactionSource.Manual).AddTo(db.FinancialTransactions);
        if (transfer.IsFailure)
        {
            return transfer.Error;
        }

        await db.SaveChangesAsync(ct);
        return transfer.Value!.Id;
    }
}
