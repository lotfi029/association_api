using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KPW: the other costs of one production line. Each route reads the line through its kitchen scope (404) and hands the work to
/// the request's handler (KOC), with the line fixed - one set of rules, one payment flow.
/// </summary>
internal static class LineOtherCostLoad
{
    public static async Task<Result<ProductionLine>> LineAsync(KitchenDbContext db, IKitchenContext kitchenContext, Guid lineId, CancellationToken ct)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(l => l.Id == lineId, ct);
        return line is null ? LineErrors.NotFound : line;
    }

    public static async Task<Result> CostOnLineAsync(KitchenDbContext db, Guid lineId, Guid costId, CancellationToken ct) =>
        await db.ProductionRequestOtherCosts.AsNoTracking().AnyAsync(c => c.Id == costId && c.LineId == lineId, ct)
            ? Result.Success()
            : ProductionRequestErrors.OtherCostNotFound;
}

internal sealed class GetLineOtherCostsHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenFundReader fund, ICurrentUser currentUser)
    : IQueryHandler<GetLineOtherCostsQuery, IReadOnlyList<RequestOtherCost>>
{
    public async Task<Result<IReadOnlyList<RequestOtherCost>>> HandleAsync(GetLineOtherCostsQuery query, CancellationToken ct = default)
    {
        Result<ProductionLine> line = await LineOtherCostLoad.LineAsync(db, kitchenContext, query.LineId, ct);
        if (line.IsFailure)
        {
            return line.Error;
        }

        Result<IReadOnlyList<RequestOtherCost>> all = await new GetRequestOtherCostsHandler(db, kitchenContext, fund, currentUser)
            .HandleAsync(new GetRequestOtherCostsQuery(line.Value!.RequestId), ct);
        if (all.IsFailure)
        {
            return all.Error;
        }

        IReadOnlyList<RequestOtherCost> own = [.. all.Value!.Where(c => c.LineId == query.LineId)];
        return Result.Success(own);
    }
}

internal sealed class AddLineOtherCostHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<AddLineOtherCostCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddLineOtherCostCommand command, CancellationToken ct = default)
    {
        Result<ProductionLine> line = await LineOtherCostLoad.LineAsync(db, kitchenContext, command.LineId, ct);
        if (line.IsFailure)
        {
            return line.Error;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.Value!.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        return await new AddRequestOtherCostHandler(db, kitchenContext, currentUser, time).HandleAsync(
            new AddRequestOtherCostCommand(line.Value!.RequestId, command.LineId, command.NameAr, command.UnitAmount, command.Quantity, command.Note), ct);
    }
}

internal sealed class UpdateLineOtherCostHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenFundReader fund, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<UpdateLineOtherCostCommand>
{
    public async Task<Result> HandleAsync(UpdateLineOtherCostCommand command, CancellationToken ct = default)
    {
        Result<ProductionLine> line = await LineOtherCostLoad.LineAsync(db, kitchenContext, command.LineId, ct);
        if (line.IsFailure)
        {
            return line.Error;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.Value!.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Result own = await LineOtherCostLoad.CostOnLineAsync(db, command.LineId, command.CostId, ct);
        if (own.IsFailure)
        {
            return own;
        }

        return await new UpdateRequestOtherCostHandler(db, kitchenContext, fund, currentUser, time).HandleAsync(new UpdateRequestOtherCostCommand(
            line.Value!.RequestId, command.CostId, command.LineId, command.NameAr, command.UnitAmount, command.Quantity, command.Note), ct);
    }
}

internal sealed class RemoveLineOtherCostHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenFundReader fund, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<RemoveLineOtherCostCommand>
{
    public async Task<Result> HandleAsync(RemoveLineOtherCostCommand command, CancellationToken ct = default)
    {
        Result<ProductionLine> line = await LineOtherCostLoad.LineAsync(db, kitchenContext, command.LineId, ct);
        if (line.IsFailure)
        {
            return line.Error;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.Value!.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Result own = await LineOtherCostLoad.CostOnLineAsync(db, command.LineId, command.CostId, ct);
        if (own.IsFailure)
        {
            return own;
        }

        return await new RemoveRequestOtherCostHandler(db, kitchenContext, fund, currentUser, time)
            .HandleAsync(new RemoveRequestOtherCostCommand(line.Value!.RequestId, command.CostId, command.Reason), ct);
    }
}

internal sealed class AddLineOtherCostValidator : OtherCostValidatorBase<AddLineOtherCostCommand>
{
    public AddLineOtherCostValidator()
        : base(c => c.NameAr, c => c.UnitAmount, c => c.Quantity, c => c.Note)
    {
    }
}

internal sealed class UpdateLineOtherCostValidator : OtherCostValidatorBase<UpdateLineOtherCostCommand>
{
    public UpdateLineOtherCostValidator()
        : base(c => c.NameAr, c => c.UnitAmount, c => c.Quantity, c => c.Note)
    {
    }
}

internal sealed class RemoveLineOtherCostValidator : AbstractValidator<RemoveLineOtherCostCommand>
{
    public RemoveLineOtherCostValidator() =>
        RuleFor(c => c.Reason).MaximumLength(450).WithMessage("السبب أطول من 450 حرفًا.");
}
