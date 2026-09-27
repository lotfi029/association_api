using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Application.Features.Meals;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Production;

internal sealed class SetProductionOrderSponsorValidator : AbstractValidator<SetProductionOrderSponsorCommand>
{
    public SetProductionOrderSponsorValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Production.Create. KS-A2 (P2): override an OPEN order's sponsor (an active supplier or
/// donor; null clears it). The meal batch copies the order's sponsor at produce.</summary>
internal sealed class SetProductionOrderSponsorHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers)
    : ICommandHandler<SetProductionOrderSponsorCommand>
{
    public async Task<Result> HandleAsync(SetProductionOrderSponsorCommand command, CancellationToken ct = default)
    {
        ProductionOrder? order = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure(ProductionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, order.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (!order.IsOpen)
        {
            return Result.Failure(ProductionErrors.NotDraft);
        }

        if (!await Sponsors.IsActiveAsync(suppliers, command.SponsorSupplierId, ct))
        {
            return Result.Failure(MealErrors.SponsorNotFound);
        }

        order.SetSponsor(command.SponsorSupplierId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
