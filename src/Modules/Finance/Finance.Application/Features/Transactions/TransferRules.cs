using BuildingBlocks;
using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

internal sealed record TransferAccounts(ResolvedAccount From, ResolvedAccount To);

/// <summary>
/// D-FIN-14: a transfer moves money between two different accounts (Cash→Bank, Bank→Cash, Bank→Bank, Cash→Cash), in one
/// fund or across funds (inter-fund when the funds differ). The same account twice is a 400. Both accounts must be in scope
/// to create or edit one (the register shows it from either side; approving it needs both, <c>TransactionApproval</c>).
/// Never income or expense (FR-21): no category, no payment-method rule.
/// </summary>
internal static class TransferRules
{
    public static async Task<Result<TransferAccounts>> CheckAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, DateOnly date, Guid? fromAccountId, Guid? toAccountId,
        PaymentMethod? method, CancellationToken ct)
    {
        _ = method;
        if (date > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure<TransferAccounts>(FinanceErrors.FutureDate);
        }

        if (fromAccountId is not Guid fromId || toAccountId is not Guid toId)
        {
            return Result.Failure<TransferAccounts>(TransactionErrors.AccountRequired);
        }

        if (fromId == toId)
        {
            return Result.Failure<TransferAccounts>(TransactionErrors.SameAccount);
        }

        Result<ResolvedAccount> from = await TransactionRules.ResolveAccountAsync(db, fundContext, fromId, ct);
        if (from.IsFailure)
        {
            return Result.Failure<TransferAccounts>(from.Error);
        }

        Result<ResolvedAccount> to = await TransactionRules.ResolveAccountAsync(db, fundContext, toId, ct);
        if (to.IsFailure)
        {
            return Result.Failure<TransferAccounts>(to.Error);
        }

        foreach (ResolvedAccount a in new[] { from.Value!, to.Value! })
        {
            if (!a.IsActive)
            {
                return Result.Failure<TransferAccounts>(FinanceErrors.AccountInactive);
            }

            if (!a.FundIsActive)
            {
                return Result.Failure<TransferAccounts>(FinanceErrors.FundInactive);
            }
        }

        return Result.Success(new TransferAccounts(from.Value!, to.Value!));
    }
}
