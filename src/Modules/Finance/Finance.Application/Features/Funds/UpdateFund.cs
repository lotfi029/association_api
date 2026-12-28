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

        if (fund.IsPocket)
        {
            return Result.Failure(FinanceErrors.PocketSettings);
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
/// The accounts stay as they are; a stopped fund refuses every posting from it. A program's pocket stops with its program
/// (409 <c>Finance.PocketSettings</c>), and the fund that holds the pockets not before them (409 <c>Finance.FundHasPockets</c>).</summary>
internal sealed class SetFundActiveHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<SetFundActiveCommand>
{
    public async Task<Result> HandleAsync(SetFundActiveCommand command, CancellationToken ct = default)
    {
        if (command.IsActive)
        {
            await FundModules.LockAsync(db, ct);
        }

        // A posting locks the fund last, then checks that it runs: one at the same moment is either in the sum below or refused.
        await MoneyLedgerEngine.LockFundsAsync(db, [command.Id], ct);
        Fund? fund = await db.Funds.ApplyFundScope(fundContext).FirstOrDefaultAsync(f => f.Id == command.Id, ct);
        if (fund is null)
        {
            return Result.Failure(FinanceErrors.FundNotFound);
        }

        if (fund.IsPocket)
        {
            return Result.Failure(FinanceErrors.PocketSettings);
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

            if (await db.Funds.ApplyFundScope(fundContext).AnyAsync(f => f.ParentFundId == fund.Id && f.IsActive, ct))
            {
                return Result.Failure(FinanceErrors.FundHasPockets);
            }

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
