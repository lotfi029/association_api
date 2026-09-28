using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class RequestProductionMaterialsValidator : AbstractValidator<RequestProductionMaterialsCommand>
{
    public RequestProductionMaterialsValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>SE-A2 (F4): one ingredient still missing from the kitchen's store when the fallback runs.</summary>
internal sealed record MissingIngredient(Guid ProductId, string ProductNameAr, decimal Needed, decimal InKitchenStore, decimal Missing);

/// <summary>
/// Kitchen.Production.Create + the kitchen writable guard + an Active season. SE-A2 (F4) - KS-A2's P14 kept as
/// the <b>manual fallback</b> to the automatic top-up (for example the purchase order was cancelled and the
/// goods came another way). AwaitingPurchase only. For all of the plan's orders waiting on the same purchase:
/// what they still need (<see cref="TopUpService.StillNeededAsync"/>) against what the kitchen's store now holds
/// (net of open requests, P5). Anything the store can't cover → 409 <c>Production.MaterialsStillMissing</c> with
/// the lines in <c>extensions.lines</c> (raising a partial top-up would leave the orders waiting on stock nothing
/// is bringing). Otherwise a <c>TopUp</c> request for the need, linked, and the orders move to AwaitingMaterials
/// - or Ready when nothing needs requesting. <c>PurchaseOrderReceived</c> with a full receipt does the same
/// automatically (F3).
/// </summary>
internal sealed class RequestProductionMaterialsHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products,
    IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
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
        List<Guid> planLineIds = await db.ProductionPlanLines.Where(l => l.PlanId == planId).Select(l => l.Id).ToListAsync(ct);
        List<ProductionOrder> waiting = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.PlanLineId != null && planLineIds.Contains(o.PlanLineId!.Value)
                && o.Status == ProductionOrderStatus.AwaitingPurchase && o.PurchaseOrderId == order.PurchaseOrderId)
            .OrderBy(o => o.Number)
            .ToListAsync(ct);

        // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
        await KitchenReadinessLock.AcquireAsync(db, order.KitchenId, ct);
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Dictionary<Guid, decimal> needed = await TopUpService.StillNeededAsync(db, order.KitchenId, [.. waiting.Select(o => o.Id)], today, ct);
        Guid[] productIds = [.. needed.Where(n => n.Value > 0).Select(n => n.Key)];
        Dictionary<Guid, decimal> inStore = productIds.Length == 0
            ? []
            : (await stores.GetAsync(order.KitchenId, productIds, today, ct)).ToDictionary(s => s.ProductId, s => s.InKitchenStores);

        List<(Guid ProductId, decimal Needed, decimal InStore)> shortOnes = [.. productIds
            .Select(p => (ProductId: p, Needed: needed[p], InStore: inStore.GetValueOrDefault(p)))
            .Where(x => x.Needed > x.InStore)];
        if (shortOnes.Count > 0)
        {
            var names = (await products.GetAsync([.. shortOnes.Select(s => s.ProductId)], ct)).ToDictionary(p => p.Id, p => p.NameAr);
            List<object> lines = [.. shortOnes.Select(s => (object)new MissingIngredient(
                s.ProductId, names.GetValueOrDefault(s.ProductId) ?? string.Empty, s.Needed, s.InStore, s.Needed - s.InStore))];
            return Result.Failure<ReleasePlanResult>(ProductionErrors.MaterialsStillMissing(lines));
        }

        MaterialRequest? request;
        try
        {
            request = await TopUpService.ApplyAsync(db, purchaseOrders, waiting, planId, order.PurchaseOrderId, needed, bySystem: false, today, ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" } pg && pg.ConstraintName == "IX_MaterialRequests_SourcePlanId_Live")
        {
            // A live TopUp for this purchase order already exists (the automatic one won the race).
            return Result.Failure<ReleasePlanResult>(PlanErrors.ShortageRequestExists);
        }

        return Result.Success(new ReleasePlanResult(
            [.. waiting.Select(o => o.Id)], request?.Id, request?.Number, order.PurchaseOrderId));
    }
}
