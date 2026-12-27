using BuildingBlocks;
using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

/// <summary>
/// D-FIN-14: a transfer moves money between two different accounts (Cash→Bank, Bank→Cash, Bank→Bank, Cash→Cash), and
/// the money stays the same fund's (moving it to another fund is a <see cref="TransactionType.FundTransfer"/>). The same account
/// twice is a 400. Never income or expense (FR-21): no category, no payment-method rule.
/// </summary>
internal static class TransferRules
{
    /// <param name="complete">False for a Draft: the accounts it still waits for are asked for by submit.</param>
    public static async Task<Result<DocumentPlace>> CheckAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, DateOnly date, Guid? fromAccountId, Guid? toAccountId,
        Guid? fundId, bool complete, CancellationToken ct)
    {
        if (date > OrganizationCalendar.Today(timeProvider))
        {
            return FinanceErrors.FutureDate;
        }

        if (complete && (fromAccountId is null || toAccountId is null))
        {
            return TransactionErrors.AccountRequired;
        }

        if (fromAccountId is not null && fromAccountId == toAccountId)
        {
            return TransactionErrors.SameAccount;
        }

        foreach (Guid id in new[] { fromAccountId, toAccountId }.OfType<Guid>())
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

        return await TransactionRules.PlaceAsync(db, fundContext, fundId, ct);
    }
}
