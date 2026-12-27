using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Funds;

internal sealed class UpdateFundValidator : AbstractValidator<UpdateFundCommand>
{
    public UpdateFundValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Finance.Funds.Manage. Names and notes only - the code and the kind never change.</summary>
internal sealed class UpdateFundHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<UpdateFundCommand>
{
    public async Task<Result> HandleAsync(UpdateFundCommand command, CancellationToken ct = default)
    {
        Fund? fund = await db.Funds.ApplyFundScope(fundContext).FirstOrDefaultAsync(f => f.Id == command.Id, ct);
        if (fund is null)
        {
            return Result.Failure(FinanceErrors.FundNotFound);
        }

        Result updateResult = fund.Update(command.NameAr.Trim(), command.Notes);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Funds.Manage (plan route <c>POST /funds/{id}/status</c>). The general fund never stops (409
/// <c>Finance.SystemFund</c>); any other stops only at zero (409 <c>Finance.FundNotEmpty</c>): the sum of its own movements, bank
/// and cash together (<see cref="FundBalances"/>). With documents waiting on it (<see cref="FundWaiting"/>) it stops once the
/// caller confirms (409 <c>Finance.FundHasWaiting</c> with how many): they stay Drafts and post after it runs again.
/// Its accounts may stay active: a stopped fund refuses every posting on them.</summary>
internal sealed class SetFundActiveHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<SetFundActiveCommand>
{
    public async Task<Result> HandleAsync(SetFundActiveCommand command, CancellationToken ct = default)
    {
        if (command.IsActive)
        {
            await FundModules.LockAsync(db, ct);
        }

        Fund? fund = await db.Funds.ApplyFundScope(fundContext).FirstOrDefaultAsync(f => f.Id == command.Id, ct);
        if (fund is null)
        {
            return Result.Failure(FinanceErrors.FundNotFound);
        }

        if (command.IsActive)
        {
            Result free = await FundModules.CheckFreeAsync(db, fundContext, fund.ServesModule, fund.Id, ct);
            if (free.IsFailure)
            {
                return free;
            }

            fund.Activate();

        }
        else
        {
            if (fund.NeverStops)
            {
                return Result.Failure(FinanceErrors.SystemFund);
            }

            // The fund's accounts, and any other its money is on, are locked first: a posting locks them too, then checks that the
            // fund is active. So one that runs at the same moment is either in the sum below or refused.
            List<Guid> accountIds = await db.FinancialAccounts.ApplyFundScope(fundContext)
                .Where(a => a.FundId == fund.Id).Select(a => a.Id)
                .Union(db.MoneyLedger.ApplyFundScope(fundContext).Where(e => e.FundId == fund.Id).Select(e => e.AccountId))
                .ToListAsync(ct);
            await MoneyLedgerEngine.LockAccountsAsync(db, accountIds, ct);
            Dictionary<Guid, decimal> balance = await FundBalances.TotalsAsync(
                db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext).Where(e => e.FundId == fund.Id), ct);
            if (balance.GetValueOrDefault(fund.Id) != 0m)
            {
                return Result.Failure(FinanceErrors.FundNotEmpty);
            }

            int waiting = command.ConfirmWaiting ? 0 : await FundWaiting.On(db.FinancialTransactions.ApplyFundScope(fundContext), [fund.Id]).CountAsync(ct);
            if (waiting > 0)
            {
                return Result.Failure(FinanceErrors.FundHasWaiting(waiting));
            }

            Result deactivateResult = fund.Deactivate();
            if (deactivateResult.IsFailure)
            {
                return deactivateResult.Error;
            }

        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
