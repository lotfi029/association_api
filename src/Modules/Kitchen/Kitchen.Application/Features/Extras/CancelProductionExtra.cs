using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

internal sealed class CancelProductionExtraValidator : AbstractValidator<CancelProductionExtraCommand>
{
    public CancelProductionExtraValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإلغاء مطلوب.").MaximumLength(500);
}

/// <summary>Cancel a pending or approved extra while its line has not run (409 <c>Extra.AlreadyInUse</c> after a run). An approved
/// one's extra ingredient row is removed (a recorded BR-007 exception: a configuration row of an unproduced line, the K4
/// draft-recipe precedent); readiness runs. Lock order: kitchen row → readiness lock → writes.</summary>
internal sealed class CancelProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders)
    : ICommandHandler<CancelProductionExtraCommand>
{
    public async Task<Result> HandleAsync(CancelProductionExtraCommand command, CancellationToken ct = default)
    {
        ProductionExtra? extra = await db.ProductionExtras.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(x => x.Id == command.Id, ct);
        if (extra is null)
        {
            return ExtraErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, extra.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        await KitchenReadinessLock.AcquireAsync(db, extra.KitchenId, ct);
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == extra.ProductionLineId, ct);
        if (extra.Status == ExtraStatus.Approved && line is { RunCount: > 0 })
        {
            return ExtraErrors.AlreadyInUse;
        }

        Result cancelled = extra.Cancel(command.Reason ?? string.Empty, bySystem: false);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        if (extra.ProductionLineIngredientId is { } rowId)
        {
            await db.ProductionLineIngredients.Where(i => i.Id == rowId).ExecuteDeleteAsync(ct);
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, extra.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
