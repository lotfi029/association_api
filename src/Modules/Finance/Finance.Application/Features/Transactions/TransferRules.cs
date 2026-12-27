using BuildingBlocks;
using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

internal sealed record TransferAccounts(ResolvedAccount From, ResolvedAccount To);

/// <summary>Where a Draft transfer stands: the accounts it has so far, and their funds.</summary>
internal sealed record TransferPlace(Guid? FromAccountId, Guid FundId, FundKind FundKind, Guid? ToAccountId, Guid? ToFundId);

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
        Result<(ResolvedAccount? From, ResolvedAccount? To)> given = await CheckGivenAsync(
            db, fundContext, timeProvider, date, fromAccountId, toAccountId, method, accountsRequired: true, ct);
        return given.IsFailure
            ? Result.Failure<TransferAccounts>(given.Error)
            : Result.Success(new TransferAccounts(given.Value.From!, given.Value.To!));
    }

    /// <summary>A Draft: the same rules on the accounts it has. With no paying account it waits on <paramref name="waitingFundId"/>
    /// (null: the general fund), as an income or an expense does (<see cref="TransactionRules.WaitingFundAsync"/>).</summary>
    public static async Task<Result<TransferPlace>> CheckDraftAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, DateOnly date, Guid? fromAccountId, Guid? toAccountId,
        Guid? waitingFundId, PaymentMethod? method, CancellationToken ct)
    {
        Result<(ResolvedAccount? From, ResolvedAccount? To)> given = await CheckGivenAsync(
            db, fundContext, timeProvider, date, fromAccountId, toAccountId, method, accountsRequired: false, ct);
        if (given.IsFailure)
        {
            return Result.Failure<TransferPlace>(given.Error);
        }

        (ResolvedAccount? from, ResolvedAccount? to) = given.Value;
        if (from is not null)
        {
            return Result.Success(new TransferPlace(from.Id, from.FundId, from.FundKind, to?.Id, to?.FundId));
        }

        Result<DocumentPlace> waiting = await TransactionRules.WaitingFundAsync(db, fundContext, waitingFundId, ct);
        return waiting.IsFailure
            ? Result.Failure<TransferPlace>(waiting.Error)
            : Result.Success(new TransferPlace(null, waiting.Value!.FundId, waiting.Value!.FundKind, to?.Id, to?.FundId));
    }

    private static async Task<Result<(ResolvedAccount? From, ResolvedAccount? To)>> CheckGivenAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, DateOnly date, Guid? fromAccountId, Guid? toAccountId,
        PaymentMethod? method, bool accountsRequired, CancellationToken ct)
    {
        _ = method;
        if (date > OrganizationCalendar.Today(timeProvider))
        {
            return FinanceErrors.FutureDate;
        }

        if (accountsRequired && (fromAccountId is null || toAccountId is null))
        {
            return TransactionErrors.AccountRequired;
        }

        if (fromAccountId is not null && fromAccountId == toAccountId)
        {
            return TransactionErrors.SameAccount;
        }

        ResolvedAccount?[] sides = [null, null];
        Guid?[] ids = [fromAccountId, toAccountId];
        for (int i = 0; i < ids.Length; i++)
        {
            if (ids[i] is not Guid id)
            {
                continue;
            }

            Result<ResolvedAccount> account = await TransactionRules.ResolveAccountAsync(db, fundContext, id, ct);
            if (account.IsFailure)
            {
                return account.Error;
            }

            sides[i] = account.Value!;
        }

        foreach (ResolvedAccount a in sides.OfType<ResolvedAccount>())
        {
            if (!a.IsActive)
            {
                return FinanceErrors.AccountInactive;
            }

            if (!a.FundIsActive)
            {
                return FinanceErrors.FundInactive;
            }
        }

        return (sides[0], sides[1]);
    }
}
