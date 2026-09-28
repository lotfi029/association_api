using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Application.Features.Planning;
using Kitchen.Contracts;
using Kitchen.Contracts.Meals;
using Kitchen.Contracts.Planning;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class RequestProductionMaterialsValidator : AbstractValidator<RequestProductionMaterialsCommand>
{
    public RequestProductionMaterialsValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// Kitchen.Production.Create + the kitchen scope guard (writable). KS-A2 (P14): once the purchase is in,
/// the user asks for the materials. AwaitingPurchase only. P6 is recomputed for ALL of the plan's
/// AwaitingPurchase orders together (they share the purchase); anything still missing is 409
/// <c>Production.MaterialsStillMissing</c> with the missing lines in <c>extensions.lines</c>. Otherwise the
/// shortfall becomes a submitted request and the orders move to AwaitingMaterials - or Ready when nothing
/// needs requesting - through <see cref="PlanReleaseService.AwaitMaterialsAsync"/>, the release's own
/// closing step (R1 and R6 included). <c>PurchaseOrderReceived</c> never moves an order (D7).
/// </summary>
internal sealed class RequestProductionMaterialsHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products,
    IWarehouseDirectory warehouses, TimeProvider timeProvider)
    : ICommandHandler<RequestProductionMaterialsCommand, ReleasePlanResult>
{
    public async Task<Result<ReleasePlanResult>> HandleAsync(RequestProductionMaterialsCommand command, CancellationToken ct = default)
    {
        ProductionOrder? order = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure<ReleasePlanResult>(ProductionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, order.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ReleasePlanResult>(scope.Error);
        }

        Result season = await SeasonGuard.RequireActiveAsync(db, order.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<ReleasePlanResult>(season.Error);
        }

        if (order.Status != ProductionOrderStatus.AwaitingPurchase || order.PlanLineId is not { } planLineId)
        {
            return Result.Failure<ReleasePlanResult>(ProductionErrors.NotAwaitingPurchase);
        }

        Guid planId = await db.ProductionPlanLines.Where(l => l.Id == planLineId).Select(l => l.PlanId).FirstAsync(ct);
        ProductionPlan plan = await db.ProductionPlans.FirstAsync(p => p.Id == planId, ct);
        List<Guid> planLineIds = await db.ProductionPlanLines.Where(l => l.PlanId == planId).Select(l => l.Id).ToListAsync(ct);
        List<ProductionOrder> waiting = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.PlanLineId != null && planLineIds.Contains(o.PlanLineId!.Value) && o.Status == ProductionOrderStatus.AwaitingPurchase)
            .ToListAsync(ct);

        var service = new PlanReleaseService(db, kitchenContext, stores, products, warehouses, timeProvider);
        IReadOnlyList<IngredientAvailability> availability =
            await service.AvailabilityForAsync(plan, [.. waiting.Select(o => o.PlanLineId!.Value)], ct);

        List<IngredientAvailability> missing = [.. availability.Where(l => l.Missing > 0)];
        if (missing.Count > 0)
        {
            return Result.Failure<ReleasePlanResult>(ProductionErrors.MaterialsStillMissing([.. missing.Cast<object>()]));
        }

        List<(Guid ProductId, decimal Qty)> shortfall = [.. availability.Where(l => l.ToRequest > 0).Select(l => (l.ProductId, l.ToRequest))];
        ShortageRequest? created = null;
        if (shortfall.Count > 0)
        {
            created = await ShortageRequestFactory.CreateAsync(db, plan, shortfall, submit: true, ct);
            db.MaterialRequests.Add(created.Request);
            db.MaterialRequestLines.AddRange(created.Lines);
        }

        Result settled = await service.AwaitMaterialsAsync(plan.KitchenId, waiting, created?.Request, ct);
        return settled.IsFailure
            ? Result.Failure<ReleasePlanResult>(settled.Error)
            : Result.Success(new ReleasePlanResult(
                [.. waiting.Select(o => o.Id)], created?.Request.Id, created?.Request.Number, order.PurchaseOrderId));
    }
}
