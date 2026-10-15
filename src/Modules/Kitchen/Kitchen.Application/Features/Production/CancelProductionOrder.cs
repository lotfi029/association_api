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
using Kitchen.Infrastructure.Extras;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class CancelProductionOrderValidator : AbstractValidator<CancelProductionOrderCommand>
{
    public CancelProductionOrderValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Production.Cancel. D-KIT-19, widened by KW-A (K2): any open state (Draft,
/// AwaitingMaterials, Ready, MaterialsRejected) - once Produced, an order is never cancelled or
/// reversed (nothing has moved stock before Produce, so there is nothing to reverse). FIX-1 (A5/D1): a Cancel no longer
/// closes the plan (it could close it for good before the cancelled line was released again) - the plan detail shows
/// <c>CanClose</c> and the user closes it. FIX-1 (C6): a cancelled Ready order frees its reservation, so the kitchen's
/// readiness is refreshed.</summary>
internal sealed class CancelProductionOrderHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
    : ICommandHandler<CancelProductionOrderCommand>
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

        // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
        await KitchenReadinessLock.AcquireAsync(db, order.KitchenId, ct);
        order.Cancel();

        // KX (plan §3.5, R2): the order's open extras go with it - a system cancellation with a note, together with their
        // requests that have nothing issued (links superseded first). Their purchase orders stay in Inventory (Kitchen has no
        // cancel-PO event); a later receipt is recorded as «مستلم بعد الإغلاق» (C7). Each extra is locked after the readiness
        // lock (R1).
        // KXF-2 (L2): the order's own extras, unscoped - the order already passed EnsureKitchenWritableAsync above, and a
        // caller who can operate the kitchen without viewing it (Kitchens.OperateAll without ViewAll) must not leave them open.
        Guid[] extraIds = await db.ProductionExtras.AsNoTracking()
            .Where(e => e.ProductionOrderId == order.Id && (e.Status == ExtraStatus.PendingApproval || e.Status == ExtraStatus.Approved))
            .OrderBy(e => e.Id).Select(e => e.Id).ToArrayAsync(ct);
        foreach (Guid extraId in extraIds)
        {
            ProductionExtra? extra = await ExtraLock.LockAsync(db, extraId, ct);
            if (extra is null || !extra.IsOpen)
            {
                continue;
            }

            if (extra.Status == ExtraStatus.Approved)
            {
                await ExtraDocuments.CancelOpenRequestsAsync(db, extra, ct);
            }

            extra.Cancel("أُلغي أمر الإنتاج", bySystem: true);
        }
        await db.SaveChangesAsync(ct);

        await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, order.KitchenId, OrganizationCalendar.Today(timeProvider), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
