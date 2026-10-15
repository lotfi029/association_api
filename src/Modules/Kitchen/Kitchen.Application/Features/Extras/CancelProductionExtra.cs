using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Extras;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

internal sealed class CancelProductionExtraValidator : AbstractValidator<CancelProductionExtraCommand>
{
    public CancelProductionExtraValidator() =>
        RuleFor(c => c.Reason).NotEmpty().WithMessage("اكتب سبب إلغاء المادة الإضافية.")
            .Must(r => r is null || r.Trim().Length is >= 3 and <= 500).WithMessage("سبب الإلغاء من 3 إلى 500 حرف.");
}

/// <summary>
/// KX (plan §2.1, C9, R1, R2): <c>Kitchen.Extras.Cancel</c>, the kitchen's own action (writable kitchen scope). A pending
/// extra is simply cancelled. An approved one only while NOTHING was issued on its requests, received on its purchase order
/// or consumed (the order not Produced) - otherwise 409 <c>Extra.AlreadyInUse</c>; then its open requests are cancelled
/// (links superseded first, R2), its order line deleted (C9, the history row first), and readiness refreshed - the order
/// can go back to Ready. An open purchase order is left in Inventory (Kitchen has no cancel-PO event); the history says so.
/// </summary>
internal sealed class CancelProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
    : ICommandHandler<CancelProductionExtraCommand>
{
    public async Task<Result> HandleAsync(CancelProductionExtraCommand command, CancellationToken ct = default)
    {
        Guid? kitchenId = await db.ProductionExtras.AsNoTracking().ApplyKitchenScope(kitchenContext)
            .Where(e => e.Id == command.Id).Select(e => (Guid?)e.KitchenId).FirstOrDefaultAsync(ct);
        if (kitchenId is not { } kitchen)
        {
            return Result.Failure(ExtraErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, kitchen, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        await KitchenReadinessLock.AcquireAsync(db, kitchen, ct);
        ProductionExtra? extra = await ExtraLock.LockAsync(db, command.Id, ct);
        if (extra is null)
        {
            return Result.Failure(ExtraErrors.NotFound);
        }

        if (!extra.IsOpen)
        {
            return Result.Failure(ExtraErrors.NotOpen);
        }

        if (extra.Status == ExtraStatus.Approved)
        {
            ProductionOrder order = await db.ProductionOrders.FirstAsync(o => o.Id == extra.ProductionOrderId, ct);
            Result inUse = await ExtraUse.EnsureUnusedAsync(db, purchaseOrders, extra, order, ct);
            if (inUse.IsFailure)
            {
                return inUse;
            }

            await ExtraDocuments.CancelOpenRequestsAsync(db, extra, ct);
            await ExtraDocuments.RemoveOrShrinkLineAsync(db, extra, 0, "أُلغيت المادة الإضافية", ct);
            if (extra.PurchaseOrderId is not null)
            {
                extra.Note("أمر الشراء يبقى في المخزن؛ يلغيه المخزن إن لزم", bySystem: true);
            }

            order.MarkLinesChanged();
        }

        Result cancelled = extra.Cancel(command.Reason!, bySystem: false);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        await db.SaveChangesAsync(ct);
        await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, kitchen, OrganizationCalendar.Today(timeProvider), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>KX (C9) + KXF-1 (L5): an approved extra is "in use" once anything was issued on its requests (any status, F3),
/// its purchase was received, or it was consumed (its order Produced). "Received" is read from the purchase-side requests'
/// history (<c>SourcePurchaseOrderId</c>) as well as the PO's received lines - a cancelled PO clears the extra's pointer, the
/// history stays.</summary>
internal static class ExtraUse
{
    public static async Task<Result> EnsureUnusedAsync(
        KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, ProductionExtra extra, ProductionOrder order, CancellationToken ct)
    {
        if (order.Status == ProductionOrderStatus.Produced)
        {
            return Result.Failure(ExtraErrors.AlreadyInUse);
        }

        ExtraRequests.Outstanding outstanding = await ExtraRequests.OutstandingAsync(db, extra.Id, ct);
        if (outstanding.Issued > 0 || outstanding.Purchase.Rows.Count > 0)
        {
            return Result.Failure(ExtraErrors.AlreadyInUse);
        }

        if (extra.PurchaseOrderId is { } po
            && (await purchaseOrders.GetLinesAsync(po, ct)).Any(l => l.ProductId == extra.ProductId && l.ReceivedQuantity > 0))
        {
            return Result.Failure(ExtraErrors.AlreadyInUse);
        }

        return Result.Success();
    }
}
