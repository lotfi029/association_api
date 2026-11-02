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

/// <summary>KXF-3 (M5): the approval note is stored on the extra (<c>DecisionNote</c>) - capped like every other note.</summary>
internal sealed class ApproveProductionExtraValidator : AbstractValidator<ApproveProductionExtraCommand>
{
    public ApproveProductionExtraValidator() =>
        RuleFor(c => c.Note).MaximumLength(500).WithMessage("ملاحظة الاعتماد بحد أقصى 500 حرف.");
}

/// <summary>
/// KX (plan §3.3, C1, R1): <c>Kitchen.Extras.Approve</c> - organisation-wide (<see cref="KitchenApprovalScope"/>). Lock
/// order (R1): the extra unlocked (only its kitchen) → the approval scope (kitchen row FOR SHARE) →
/// <c>KitchenReadinessLock</c> → the extra FOR UPDATE and its status re-read → apply. The split is RECOMPUTED (stock may have
/// moved since the request), then §3.4 is applied exactly as for an auto-approval (<see cref="ExtraApplication"/>). SoD: the
/// requester can't approve (409 <c>Extra.SelfApproval</c>).
/// </summary>
internal sealed class ApproveProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IKitchenStoreStockReader stores, IIngredientValueSource values,
    IKitchenExtraSettingsReader settings, IPurchaseOrderDirectory purchaseOrders, IWarehouseDirectory warehouses, TimeProvider timeProvider)
    : ICommandHandler<ApproveProductionExtraCommand, ProductionExtraCreated>
{
    public async Task<Result<ProductionExtraCreated>> HandleAsync(ApproveProductionExtraCommand command, CancellationToken ct = default)
    {
        Guid? kitchenId = await db.ProductionExtras.AsNoTracking().ApplyKitchenApprovalScope(kitchenContext, currentUser)
            .Where(e => e.Id == command.Id).Select(e => (Guid?)e.KitchenId).FirstOrDefaultAsync(ct);
        if (kitchenId is not { } kitchen)
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.NotFound);
        }

        Result scope = await KitchenApprovalScope.EnsureKitchenApprovalScopeAsync(db, kitchenContext, currentUser, kitchen, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ProductionExtraCreated>(scope.Error);
        }

        await KitchenReadinessLock.AcquireAsync(db, kitchen, ct);
        ProductionExtra? extra = await ExtraLock.LockAsync(db, command.Id, ct);
        if (extra is null)
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.NotFound);
        }

        if (extra.Status != ExtraStatus.PendingApproval)
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.NotPending);
        }

        ProductionOrder order = await db.ProductionOrders.FirstAsync(o => o.Id == extra.ProductionOrderId, ct);
        if (!order.IsOpen)
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.OrderNotOpen);
        }

        ProductionPlan? plan = order.PlanLineId is { } planLineId
            ? await db.ProductionPlanLines.Where(l => l.Id == planLineId).Join(db.ProductionPlans, l => l.PlanId, p => p.Id, (l, p) => p).FirstOrDefaultAsync(ct)
            : null;

        ExtraEstimate estimate = await new ExtraCalculator(db, kitchenContext, currentUser, stores, values, settings, purchaseOrders, timeProvider)
            .EstimateAsync(order, plan, extra.ProductId, extra.Quantity, extra.Id, ct);
        Result setSplitResult = extra.SetSplit(estimate.FromKitchen, estimate.FromStore, estimate.ToPurchase, estimate.UnitValue, estimate.Value, extra.ApprovalRequired);
        if (setSplitResult.IsFailure)
        {
            return setSplitResult.Error;
        }


        Result approved = extra.Approve(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime, command.Note);
        if (approved.IsFailure)
        {
            return Result.Failure<ProductionExtraCreated>(approved.Error);
        }

        Result applied = await new ExtraApplication(db, stores, warehouses, timeProvider).ApplyAsync(extra, order, plan, command.StoreWarehouseId, ct);
        if (applied.IsFailure)
        {
            return Result.Failure<ProductionExtraCreated>(applied.Error);
        }

        await db.SaveChangesAsync(ct);
        await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, kitchen, OrganizationCalendar.Today(timeProvider), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success(new ProductionExtraCreated(extra.Id, extra.Number, extra.Status.ToString()));
    }
}
