using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Infrastructure;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Funds;

internal sealed class CreateFundValidator : AbstractValidator<CreateFundCommand>
{
    public CreateFundValidator()
    {
        RuleFor(c => c.Code).NotEmpty().MaximumLength(20);
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Finance.Funds.Manage. A new fund is always <c>Other</c> (D-FIN-7); the code is unique and immutable. Org-wide
/// administration, like Warehouse/Kitchen create - no scope check on a fund that does not exist yet.</summary>
internal sealed class CreateFundHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser) : ICommandHandler<CreateFundCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateFundCommand command, CancellationToken ct = default)
    {
        if (command.AllowNegative && !currentUser.HasPermission(FinancePermissions.Funds.AllowNegative))
        {
            return Result.Failure<Guid>(FinanceErrors.AllowNegativeRequired);
        }

        Result<FundModule?> module = FundModules.Parse(command.ServesModule);
        if (module.IsFailure)
        {
            return Result.Failure<Guid>(module.Error);
        }

        string code = command.Code.Trim().ToUpperInvariant();
        if (await db.Funds.AnyAsync(f => f.Code == code, ct))
        {
            return Result.Failure<Guid>(FinanceErrors.FundCodeTaken);
        }

        if (module.Value is not null)
        {
            await FundModules.LockAsync(db, ct);
            Result free = await FundModules.CheckFreeAsync(db, fundContext, module.Value, null, ct);
            if (free.IsFailure)
            {
                return Result.Failure<Guid>(free.Error);
            }
        }

        Result<Fund> fundResult = Fund.Create(code, command.NameAr.Trim(), command.Notes).AddTo(db.Funds);
        if (fundResult.IsFailure)
        {
            return fundResult.Error;
        }

        Fund fund = fundResult.Value!;
        fund.SetAllowNegative(command.AllowNegative);
        fund.Serve(module.Value);
        await db.SaveChangesAsync(ct);
        return Result.Success(fund.Id);
    }
}
