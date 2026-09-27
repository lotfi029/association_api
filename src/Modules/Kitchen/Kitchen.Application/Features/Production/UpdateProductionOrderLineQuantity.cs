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

internal sealed class UpdateProductionOrderLineQuantityValidator : AbstractValidator<UpdateProductionOrderLineQuantityCommand>
{
    public UpdateProductionOrderLineQuantityValidator()
    {
        RuleFor(c => c.LineId).NotEmpty();
        RuleFor(c => c.ActualQty).GreaterThan(0);
    }
}

/// <summary>Kitchen.Production.Create (line management is part of editing a Draft, N8's own
/// asymmetry). <c>ActualQty</c> is the only editable field on a line - the recipe's own
/// <c>PlannedQty</c> is fixed once the order is created.</summary>
internal sealed class UpdateProductionOrderLineQuantityHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<UpdateProductionOrderLineQuantityCommand>
{
    public async Task<Result> HandleAsync(UpdateProductionOrderLineQuantityCommand command, CancellationToken ct = default)
    {
        ProductionOrderLine? line = await db.ProductionOrderLines.FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return Result.Failure(ProductionErrors.LineNotFound);
        }

        ProductionOrder? order = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == line.OrderId, ct);
        if (order is null)
        {
            return Result.Failure(ProductionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, order.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        // KW-A (K2): line quantities can change in any open state.
        if (!order.IsOpen)
        {
            return Result.Failure(ProductionErrors.NotDraft);
        }

        line.UpdateActualQuantity(command.ActualQty);
        order.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
