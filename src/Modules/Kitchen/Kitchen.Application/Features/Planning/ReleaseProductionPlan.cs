using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class ReleaseProductionPlanValidator : AbstractValidator<ReleaseProductionPlanCommand>
{
    public ReleaseProductionPlanValidator() => RuleFor(c => c.PlanId).NotEmpty();
}

/// <summary>
/// Kitchen.Plans.Approve. KW-A (K4): releases a plan to production in one transaction
/// (<c>DomainEventDispatchDecorator</c>'s own). KS-A2 (P12/P13) moved the steps into
/// <see cref="PlanReleaseService"/>, shared with the quick production request - KW's R1-R3 and R6 are
/// kept there unchanged, and P13's purchase branch applies to both. This handler loads and scope-checks
/// (writable) the plan; <c>?storeWarehouseId=</c> picks the store a purchase is for (required when the
/// kitchen has several stores, or none - legacy mode).
/// </summary>
internal sealed class ReleaseProductionPlanHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products,
    IWarehouseDirectory warehouses, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
    : ICommandHandler<ReleaseProductionPlanCommand, ReleasePlanResult>
{
    public async Task<Result<ReleasePlanResult>> HandleAsync(ReleaseProductionPlanCommand command, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == command.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure<ReleasePlanResult>(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ReleasePlanResult>(scope.Error);
        }

        Result season = await SeasonGuard.RequireActiveAsync(db, plan.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<ReleasePlanResult>(season.Error);
        }

        // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
        await KitchenReadinessLock.AcquireAsync(db, plan.KitchenId, ct);
        var service = new PlanReleaseService(db, kitchenContext, stores, products, warehouses, purchaseOrders, timeProvider);
        Result<ReleaseOutcome> released = await service.ReleaseAsync(plan, command.StoreWarehouseId, PurchaseSources.KitchenPlanRelease, ct);
        if (released.IsFailure)
        {
            return Result.Failure<ReleasePlanResult>(released.Error);
        }

        ReleaseOutcome outcome = released.Value!;
        return Result.Success(new ReleasePlanResult(
            [.. outcome.Orders.Select(o => o.Id)], outcome.Request?.Id, outcome.Request?.Number, outcome.PurchaseOrderId));
    }
}
