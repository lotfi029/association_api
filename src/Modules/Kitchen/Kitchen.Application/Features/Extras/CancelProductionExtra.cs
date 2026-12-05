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
    public CancelProductionExtraValidator() => RuleFor(c => c.Reason).MaximumLength(500);
}

/// <summary>Plan A1 (Q3): «حذف من البند» while the line has not produced the extra (409 <c>Extra.AlreadyProduced</c> after). Its extra
/// ingredient row is removed (a recorded BR-007 exception: a configuration row of an unproduced line, the K4 draft-recipe
/// precedent); what the line held for it beyond its other needs goes back to the store's shared stock; readiness runs.
/// Lock order: kitchen row → readiness lock → writes.</summary>
internal sealed class CancelProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, TimeProvider time)
    : ICommandHandler<CancelProductionExtraCommand>
{
    public async Task<Result> HandleAsync(CancelProductionExtraCommand command, CancellationToken ct = default)
    {
        ProductionExtra? extra = await db.ProductionExtras.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(x => x.Id == command.Id, ct);
        if (extra is null)
        {
            return ExtraErrors.NotFound;
        }

        await KitchenReadinessLock.AcquireAsync(db, ct);
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == extra.ProductionLineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        if (extra.IsOpen && ExtraRules.Produced(line))
        {
            return ExtraErrors.AlreadyProduced;
        }

        Result cancelled = extra.Cancel(command.Reason, bySystem: false);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        if (extra.ProductionLineIngredientId is { } rowId)
        {
            await db.ProductionLineIngredients.Where(i => i.Id == rowId).ExecuteDeleteAsync(ct);
        }

        await db.SaveChangesAsync(ct);
        await ExtraRules.ReleaseSurplusAsync(db, stock, line, extra.ProductId, extra.Id, time.GetUtcNow().UtcDateTime, ct);
        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
