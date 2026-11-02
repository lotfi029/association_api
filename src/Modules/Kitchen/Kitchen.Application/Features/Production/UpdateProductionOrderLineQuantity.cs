using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class UpdateProductionOrderLineQuantityValidator : AbstractValidator<UpdateProductionOrderLineQuantityCommand>
{
    public UpdateProductionOrderLineQuantityValidator()
    {
        RuleFor(c => c.LineId).NotEmpty();
        // RV4 (KIT-L3): numeric(18,3) - 0.0004 passed GreaterThan(0), was stored as 0.000 and 500'd at confirm.
        RuleFor(c => c.ActualQty).GreaterThan(0).PrecisionScale(18, 3, true).LessThanOrEqualTo(1_000_000_000m)
            .WithMessage("الكمية يجب أن تكون أكبر من صفر، بثلاث خانات عشرية على الأكثر، ولا تتجاوز مليار.");
    }
}

/// <summary>Kitchen.Production.Create (line management is part of editing a Draft, N8's own
/// asymmetry). <c>ActualQty</c> is the only editable field on a line - the recipe's own
/// <c>PlannedQty</c> is fixed once the order is created.</summary>
internal sealed class UpdateProductionOrderLineQuantityHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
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

        // RV4 (KIT-M2): K2 keeps editing open in every open state, but a released order's quantity feeds the
        // readiness reservation - so the readiness lock is the first write (FIX-6 n2), a raise on a Ready order
        // must fit free stock (rejected, never demoted - S1), and a waiting order is re-checked after the edit.
        await KitchenReadinessLock.AcquireAsync(db, order.KitchenId, ct);
        DateOnly today = OrganizationCalendar.Today(timeProvider);

        if (order.Status == ProductionOrderStatus.Ready && command.ActualQty > line.ActualQty)
        {
            decimal otherLines = await db.ProductionOrderLines
                .Where(l => l.OrderId == order.Id && l.ProductId == line.ProductId && l.Id != line.Id)
                .SumAsync(l => l.ActualQty, ct);
            KitchenFreeStockSnapshot free = await KitchenFreeStock.ReadAsync(db, order.KitchenId, [order.Id], today, ct);
            if (otherLines + command.ActualQty > free.Free(line.ProductId))
            {
                return Result.Failure(KitchenErrors.StockReserved);
            }
        }

        Result updateActualQuantityResult = line.UpdateActualQuantity(command.ActualQty);
        if (updateActualQuantityResult.IsFailure)
        {
            return updateActualQuantityResult.Error;
        }

        order.MarkLinesChanged();
        await db.SaveChangesAsync(ct);

        if (order.Status is ProductionOrderStatus.AwaitingMaterials or ProductionOrderStatus.MaterialsRejected or ProductionOrderStatus.AwaitingPurchase)
        {
            await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, order.KitchenId, today, ct);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }
}
