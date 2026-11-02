using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

internal sealed class CreateTransferValidator : AbstractValidator<CreateTransferCommand>
{
    public CreateTransferValidator()
    {
        TransactionInput.Amount(this, c => c.Amount);
        TransactionInput.Texts(this, c => c.PaymentMethod, c => c.Reference, c => c.Notes);
        RuleFor(c => c.FromAccountId).NotEmpty();
        RuleFor(c => c.ToAccountId).NotEmpty();
    }
}

/// <summary>
/// Finance.Transactions.Create (D-FIN-14, FR-18..22). A Draft transfer between two different accounts in scope - Cash→Bank,
/// Bank→Cash, Bank→Bank or Cash→Cash; <c>IsInterFund</c> when the accounts' funds differ (the common way to fund the
/// kitchen: the general cash box → the kitchen cash box). The same account twice is a 400 (<see cref="TransferRules"/>).
/// Numbered <c>TRF_</c>. Its approval posts TransferOut on the source and TransferIn on the destination in one transaction
/// (<see cref="TransactionApproval"/>); a transfer is never income or expense (FR-21).
/// </summary>
internal sealed class CreateTransferHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateTransferCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateTransferCommand command, CancellationToken ct = default)
    {
        PaymentMethod? method = TransactionInput.Method(command.PaymentMethod);
        Result<TransferAccounts> checkd = await TransferRules.CheckAsync(
            db, fundContext, timeProvider, command.Date, command.FromAccountId, command.ToAccountId, method, ct);
        if (checkd.IsFailure)
        {
            return Result.Failure<Guid>(checkd.Error);
        }

        TransferAccounts t = checkd.Value!;
        foreach (Guid fundId in new[] { t.From.FundId, t.To.FundId }.Distinct())
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<Guid>(scope.Error);
            }
        }

        string number = await DocumentNumbering.NextAsync(db, "trf", "TRF", ct);
        Result<FinancialTransaction> transferResult = FinancialTransaction.NewTransfer(
            number, command.Date, command.Amount, t.From.Id, t.From.FundId, t.From.FundKind, t.To.Id, t.To.FundId, method,
            command.Reference, command.Notes, Guid.Parse(currentUser.UserId!)).AddTo(db.FinancialTransactions);
        if (transferResult.IsFailure)
        {
            return transferResult.Error;
        }

        FinancialTransaction transfer = transferResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(transfer.Id);
    }
}
