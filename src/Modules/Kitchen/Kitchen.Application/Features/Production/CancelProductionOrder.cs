using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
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

/// <summary>Kitchen.Production.Cancel. D-KIT-19: Draft only - once Produced, an order is never
/// cancelled or reversed (nothing has moved stock at Draft, so there is nothing to reverse).</summary>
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

        if (order.Status != ProductionOrderStatus.Draft)
        {
            return Result.Failure(ProductionErrors.NotDraft);
        }

        order.Cancel();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
