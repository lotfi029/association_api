using BuildingBlocks;
using BuildingBlocks.Outbox;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Events;
using Kitchen.Contracts.Meals;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

/// <summary>KS-A2 (P12/P13): the source of a purchase raised by a release - Inventory's own
/// <c>PurchaseOrderSource</c> member names, carried as a string on the event.</summary>
internal static class PurchaseSources
{
    public const string KitchenMealCheck = "KitchenMealCheck";
    public const string KitchenPlanRelease = "KitchenPlanRelease";
}

/// <summary>What a release did: the target orders, the request (reused or new), the purchase order raised
/// instead (P13), and the availability snapshot the decision used (empty when a live request was reused).</summary>
internal sealed record ReleaseOutcome(
    IReadOnlyList<ProductionOrder> Orders, MaterialRequest? Request, Guid? PurchaseOrderId, IReadOnlyList<IngredientAvailability> Lines);

/// <summary>
/// KS-A2 (P12/P13): the ONE release step, extracted from KW-A's <c>ReleaseProductionPlanHandler</c> and
/// shared by it and the quick production request (P12) - there is no second pipeline. KW's steps are kept
/// as they were: R3 (Draft plan orders are adopted), the live-request reuse, R6 (23505 on
/// <c>IX_MaterialRequests_SourcePlanId_Live</c> returns at once with no further command), and R1 via
/// <see cref="ProductionReadinessService"/>. P13 adds one branch where KW created the shortfall request:
/// the shortfall is checked against the kitchen's store (<see cref="KitchenAvailability"/>, P5/P6) and, when
/// any line is still missing, NO request is created - the orders become AwaitingPurchase with a
/// pre-assigned purchase-order id (stored on the orders and the plan) and <see cref="KitchenPurchaseRequested"/>
/// (the missing quantities only) goes on the outbox; Inventory creates the PO with that id (P10). The
/// caller has already scope-checked the plan's kitchen (writable).
/// </summary>
internal sealed class PlanReleaseService(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products,
    IWarehouseDirectory warehouses, TimeProvider timeProvider)
{
    public async Task<Result<ReleaseOutcome>> ReleaseAsync(
        ProductionPlan plan, Guid? storeWarehouseId, string purchaseSource, CancellationToken ct)
    {
        if (plan.Status == ProductionPlanStatus.Closed)
        {
            return Result.Failure<ReleaseOutcome>(PlanErrors.Closed);
        }

        List<ProductionPlanLine> lines = await db.ProductionPlanLines.Where(l => l.PlanId == plan.Id).ToListAsync(ct);
        if (lines.Count == 0)
        {
            return Result.Failure<ReleaseOutcome>(PlanErrors.NothingToGenerate);
        }

        if (plan.Status == ProductionPlanStatus.Draft)
        {
            plan.Approve();
        }

        Guid[] lineIds = [.. lines.Select(l => l.Id)];
        List<ProductionOrder> liveOrders = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.PlanLineId != null && lineIds.Contains(o.PlanLineId!.Value) && o.Status != ProductionOrderStatus.Cancelled)
            .ToListAsync(ct);

        // R3: Draft plan orders from the old generate-orders are adopted, not left producible with no
        // materials check.
        List<ProductionOrder> adopted = [.. liveOrders.Where(o => o.Status == ProductionOrderStatus.Draft)];
        List<ProductionPlanLine> toGenerate = [.. lines.Where(l => liveOrders.All(o => o.PlanLineId != l.Id))];

        if (toGenerate.Count == 0 && adopted.Count == 0)
        {
            return Result.Failure<ReleaseOutcome>(PlanErrors.NothingToGenerate);
        }

        List<ProductionOrder> targets = [.. adopted];
        if (toGenerate.Count > 0)
        {
            Result<PlanOrderBatch> batch = await PlanOrderFactory.CreateAsync(db, plan, toGenerate, ct);
            if (batch.IsFailure)
            {
                return Result.Failure<ReleaseOutcome>(batch.Error);
            }

            db.ProductionOrders.AddRange(batch.Value!.Orders);
            db.ProductionOrderLines.AddRange(batch.Value.Lines);
            targets.AddRange(batch.Value.Orders);
        }

        MaterialRequest? request = await db.MaterialRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r =>
            r.SourcePlanId == plan.Id
            && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued),
            ct);

        IReadOnlyList<IngredientAvailability> availability = [];
        if (request is not null)
        {
            if (request.Status == MaterialRequestStatus.Draft)
            {
                // SubmitMaterialRequest's own guard: a request needs lines before it is submitted.
                bool hasLines = await db.MaterialRequestLines.AnyAsync(l => l.RequestId == request.Id, ct);
                if (!hasLines)
                {
                    return Result.Failure<ReleaseOutcome>(RequestErrors.NoItems);
                }

                request.Submit();
            }
        }
        else
        {
            availability = await AvailabilityForAsync(plan, [.. targets.Select(o => o.PlanLineId!.Value)], ct);
            if (availability.Any(l => l.Missing > 0))
            {
                // P13: something is missing even from the kitchen's store - raise a purchase, no request.
                Result<Guid> purchase = await RaisePurchaseAsync(plan, targets, availability, storeWarehouseId, purchaseSource, ct);
                return purchase.IsFailure
                    ? Result.Failure<ReleaseOutcome>(purchase.Error)
                    : Result.Success(new ReleaseOutcome(targets, null, purchase.Value, availability));
            }

            List<(Guid ProductId, decimal Qty)> shortfall = [.. availability.Where(l => l.ToRequest > 0).Select(l => (l.ProductId, l.ToRequest))];
            if (shortfall.Count > 0)
            {
                ShortageRequest created = await ShortageRequestFactory.CreateAsync(db, plan, shortfall, submit: true, ct);
                db.MaterialRequests.Add(created.Request);
                db.MaterialRequestLines.AddRange(created.Lines);
                request = created.Request;
            }
        }

        Result settled = await AwaitMaterialsAsync(plan.KitchenId, targets, request, ct);
        return settled.IsFailure
            ? Result.Failure<ReleaseOutcome>(settled.Error)
            : Result.Success(new ReleaseOutcome(targets, request, null, availability));
    }

    /// <summary>P6 for the given plan lines, on the plan's own date.</summary>
    public async Task<IReadOnlyList<IngredientAvailability>> AvailabilityForAsync(ProductionPlan plan, IReadOnlyCollection<Guid> lineIds, CancellationToken ct)
    {
        IReadOnlyList<ProductionPlanRequirementItem> requirements = await PlanShortageCalculator.RequirementsAsync(db, kitchenContext, plan, lineIds, ct);
        var required = requirements.ToDictionary(r => r.ProductId, r => r.RequiredQty);
        return await KitchenAvailability.ComputeAsync(db, kitchenContext, stores, products, plan.KitchenId, required, plan.PlanDate, ct);
    }

    /// <summary>KW's closing step, unchanged: every target on the request (or on none), saved; R6 on the
    /// live-request index; with no request, the kitchen's readiness is refreshed (Ready when covered).</summary>
    public async Task<Result> AwaitMaterialsAsync(Guid kitchenId, IReadOnlyList<ProductionOrder> targets, MaterialRequest? request, CancellationToken ct)
    {
        foreach (ProductionOrder order in targets)
        {
            Result awaited = order.AwaitMaterials(request?.Id);
            if (awaited.IsFailure)
            {
                return awaited;
            }
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" } pg && pg.ConstraintName == "IX_MaterialRequests_SourcePlanId_Live")
        {
            // R6: the transaction is aborted - return at once, no further DB command; the decorator
            // rolls back on this failure Result.
            return Result.Failure(PlanErrors.ShortageRequestExists);
        }

        if (request is null)
        {
            await ProductionReadinessService.RefreshForKitchenAsync(db, kitchenId, OrganizationCalendar.Today(timeProvider), ct);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }

    private async Task<Result<Guid>> RaisePurchaseAsync(
        ProductionPlan plan, IReadOnlyList<ProductionOrder> targets, IReadOnlyList<IngredientAvailability> availability,
        Guid? storeWarehouseId, string purchaseSource, CancellationToken ct)
    {
        Result<Guid> store = await ResolveStoreAsync(plan.KitchenId, storeWarehouseId, ct);
        if (store.IsFailure)
        {
            return store;
        }

        var purchaseOrderId = Guid.CreateVersion7();
        foreach (ProductionOrder order in targets)
        {
            Result awaited = order.AwaitPurchase(purchaseOrderId);
            if (awaited.IsFailure)
            {
                return Result.Failure<Guid>(awaited.Error);
            }
        }

        plan.LinkPurchaseOrder(purchaseOrderId);
        ProductionOrder? single = targets.Count == 1 ? targets[0] : null;
        db.Outbox().Enqueue(new KitchenPurchaseRequested(
            Guid.CreateVersion7(), timeProvider.GetUtcNow(), purchaseOrderId, plan.KitchenId, store.Value, purchaseSource,
            single?.Id, plan.Id, single?.MealId, single?.Servings,
            [.. availability.Where(l => l.Missing > 0).Select(l => new KitchenPurchaseRequestedLine(l.ProductId, l.Missing))]));

        await db.SaveChangesAsync(ct);
        return Result.Success(purchaseOrderId);
    }

    /// <summary>P13: the chosen store must be one of the kitchen's active stores; with none chosen, the
    /// kitchen's only store. Legacy mode (the kitchen has no store): the PO warehouse must be given and be
    /// an active main warehouse. Otherwise <c>Production.StoreRequired</c> (400).</summary>
    private async Task<Result<Guid>> ResolveStoreAsync(Guid kitchenId, Guid? storeWarehouseId, CancellationToken ct)
    {
        IReadOnlyList<KitchenStoreRef> kitchenStores = await stores.GetStoresAsync(kitchenId, ct);
        if (kitchenStores.Count > 0)
        {
            if (storeWarehouseId is { } chosen)
            {
                return kitchenStores.Any(s => s.WarehouseId == chosen)
                    ? Result.Success(chosen)
                    : Result.Failure<Guid>(ProductionErrors.StoreRequired);
            }

            return kitchenStores.Count == 1
                ? Result.Success(kitchenStores[0].WarehouseId)
                : Result.Failure<Guid>(ProductionErrors.StoreRequired);
        }

        if (storeWarehouseId is not { } legacy)
        {
            return Result.Failure<Guid>(ProductionErrors.StoreRequired);
        }

        IReadOnlyList<WarehouseRef> main = await warehouses.GetAllAsync("Main", ct);
        return main.Any(w => w.Id == legacy && w.IsActive)
            ? Result.Success(legacy)
            : Result.Failure<Guid>(ProductionErrors.StoreRequired);
    }
}
