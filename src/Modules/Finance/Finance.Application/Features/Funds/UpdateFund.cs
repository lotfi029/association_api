using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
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

/// <summary>Finance.Funds.Manage (plan route <c>POST /funds/{id}/status</c>). A system fund is never deactivated (409
/// <c>Finance.SystemFund</c>, D-FIN-7), nor a fund that still has active accounts (409 <c>Finance.FundNotEmpty</c> - the
/// plan is silent; the conservative choice, since an inactive fund refuses every new document on those accounts).</summary>
internal sealed class SetFundActiveHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<SetFundActiveCommand>
{
    public async Task<Result> HandleAsync(SetFundActiveCommand command, CancellationToken ct = default)
    {
        Fund? fund = await db.Funds.ApplyFundScope(fundContext).FirstOrDefaultAsync(f => f.Id == command.Id, ct);
        if (fund is null)
        {
            return Result.Failure(FinanceErrors.FundNotFound);
        }

        if (command.IsActive)
        {
            fund.Activate();

        }
        else
        {
            if (fund.IsSystem)
            {
                return Result.Failure(FinanceErrors.SystemFund);
            }

            if (await db.FinancialAccounts.ApplyFundScope(fundContext).AnyAsync(a => a.FundId == fund.Id && a.IsActive, ct))
            {
                return Result.Failure(FinanceErrors.FundNotEmpty);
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
