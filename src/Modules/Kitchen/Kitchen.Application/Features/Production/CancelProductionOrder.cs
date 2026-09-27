using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class CancelProductionOrderValidator : AbstractValidator<CancelProductionOrderCommand>
{
    public CancelProductionOrderValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Production.Cancel. D-KIT-19, widened by KW-A (K2): any open state (Draft,
/// AwaitingMaterials, Ready, MaterialsRejected) - once Produced, an order is never cancelled or
/// reversed (nothing has moved stock before Produce, so there is nothing to reverse). KW-A (R5): a
/// plan whose last open order is cancelled while the rest are Produced closes itself.</summary>
internal sealed class CancelProductionOrderHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<CancelProductionOrderCommand>
{
    public async Task<Result> HandleAsync(CancelProductionOrderCommand command, CancellationToken ct = default)
    {
        ProductionOrder? order = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure(ProductionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, order.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (!order.IsOpen)
        {
            return Result.Failure(ProductionErrors.NotDraft);
        }

        order.Cancel();
        await db.SaveChangesAsync(ct);

        await PlanCompletion.TryCloseAsync(db, kitchenContext, order.PlanLineId, ct);
        return Result.Success();
    }
}
