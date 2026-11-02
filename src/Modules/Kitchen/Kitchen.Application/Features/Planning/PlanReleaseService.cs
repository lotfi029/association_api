using BuildingBlocks;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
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

    /// <summary>KX (FR-017.8): an approved extra's purchase part - Inventory's <c>PurchaseOrderSource.KitchenExtra</c>.</summary>
    public const string KitchenExtra = "KitchenExtra";
}

/// <summary>What a release did: the target orders, the Initial request (reused or new), the purchase order
/// raised for what is missing, and the availability snapshot the split used (empty when a live Initial
/// request was reused).</summary>
internal sealed record ReleaseOutcome(
    IReadOnlyList<ProductionOrder> Orders, MaterialRequest? Request, Guid? PurchaseOrderId, IReadOnlyList<IngredientAvailability> Lines);

/// <summary>
/// The ONE release step, shared by plan release and the quick production request (KS-A2 P12) - there is no
/// second pipeline. KW's steps are kept: R3 (Draft plan orders are adopted), the live-request reuse, R6 (23505
/// on <c>IX_MaterialRequests_SourcePlanId_Live</c> returns at once with no further command), R1 via
/// <see cref="ProductionReadinessService"/>.
/// <para>
/// <b>SE-A2 release rule (§3, replaces KS D7/P13).</b> For the targets' requirement (P6 availability):
/// <c>toRequest</c> = required − kitchen stock − in transit; <c>fromStore</c> = min(toRequest, what the
/// kitchen's store holds net of open requests); <c>missing</c> = toRequest − fromStore. Any
/// <c>fromStore &gt; 0</c> → an <b>Initial</b> request for those quantities, created and Submitted. Any
/// <c>missing &gt; 0</c> → <see cref="KitchenPurchaseRequested"/> for the missing quantities, with a pre-assigned
/// PO id stored on the orders and the plan. Status: missing → AwaitingPurchase; otherwise a request →
/// AwaitingMaterials; otherwise AwaitingMaterials with nothing to wait on, then the readiness pass (Ready when
/// covered). Every target is linked to the Initial request (<see cref="ProductionOrderRequest"/>), whatever
/// its status. The caller has already scope-checked the plan's kitchen (writable) and its season.
/// </para>
/// </summary>
internal sealed class PlanReleaseService(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products,
    IWarehouseDirectory warehouses, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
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
        List<ProductionOrderLine> newLines = [];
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
            newLines.AddRange(batch.Value.Lines);
        }

        // KW: a live Initial request already raised for this plan (the old generate-shortage-request) is
        // reused - submitted if still Draft - rather than split again.
        MaterialRequest? request = await db.MaterialRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r =>
            r.SourcePlanId == plan.Id && r.Purpose == MaterialRequestPurpose.Initial
            && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued),
            ct);

        IReadOnlyList<IngredientAvailability> availability = [];
        Guid? purchaseOrderId = null;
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

            List<IngredientAvailability> missing = [.. availability.Where(l => l.Missing > 0)];
            Guid? store = null;
            if (missing.Count > 0)
            {
                // Resolve the store before anything is written, so a StoreRequired 400 leaves nothing behind.
                Result<Guid> resolved = await KitchenPurchaseStore.ResolveAsync(stores, warehouses, plan.KitchenId, storeWarehouseId, ct);
                if (resolved.IsFailure)
                {
                    return Result.Failure<ReleaseOutcome>(resolved.Error);
                }

                store = resolved.Value;
            }

            List<(Guid ProductId, decimal Qty)> fromStore = [.. availability
                .Select(l => (l.ProductId, Qty: l.ToRequest - l.Missing))
                .Where(x => x.Qty > 0)];
            if (fromStore.Count > 0)
            {
                Result<ShortageRequest> createdResult = await ShortageRequestFactory.CreateAsync(
                    db, plan, fromStore, submit: true, MaterialRequestPurpose.Initial, sourcePurchaseOrderId: null, ct);
                if (createdResult.IsFailure)
                {
                    return createdResult.Error;
                }

                ShortageRequest created = createdResult.Value!;
                db.MaterialRequests.Add(created.Request);
                db.MaterialRequestLines.AddRange(created.Lines);
                request = created.Request;
            }

            if (store is { } storeId)
            {
                purchaseOrderId = RaisePurchase(plan, targets, missing, storeId, purchaseSource);
                Result shares = await AddPurchaseSharesAsync(targets, newLines, missing, purchaseOrderId.Value, ct);
                if (shares.IsFailure)
                {
                    return shares.Error;
                }
            }
        }

        foreach (ProductionOrder order in targets)
        {
            Result moved = purchaseOrderId is { } po ? order.AwaitPurchase(po) : order.AwaitMaterials(note: "released");
            if (moved.IsFailure)
            {
                return Result.Failure<ReleaseOutcome>(moved.Error);
            }
        }

        Result settled = await LinkAndSaveAsync(plan.KitchenId, targets, request, refreshReadiness: purchaseOrderId is null, ct);
        return settled.IsFailure
            ? Result.Failure<ReleaseOutcome>(settled.Error)
            : Result.Success(new ReleaseOutcome(targets, request, purchaseOrderId, availability));
    }

    /// <summary>P6 for the given plan lines, on the plan's own date.</summary>
    public async Task<IReadOnlyList<IngredientAvailability>> AvailabilityForAsync(ProductionPlan plan, IReadOnlyCollection<Guid> lineIds, CancellationToken ct)
    {
        IReadOnlyList<ProductionPlanRequirementItem> requirements = await PlanShortageCalculator.RequirementsAsync(db, plan, lineIds, OrganizationCalendar.Today(timeProvider), ct);
        var required = requirements.ToDictionary(r => r.ProductId, r => r.RequiredQty);
        return await KitchenAvailability.ComputeAsync(
            db, kitchenContext, stores, products, plan.KitchenId, required, plan.PlanDate, OrganizationCalendar.Today(timeProvider), ct);
    }

    /// <summary>KW's closing step, generalised to links: every target is linked to <paramref name="request"/>
    /// (when there is one), saved; R6 on the live-request index; then, when asked, the kitchen's readiness is
    /// refreshed (Ready when covered). The targets' statuses are already set by the caller.</summary>
    public async Task<Result> LinkAndSaveAsync(
        Guid kitchenId, IReadOnlyList<ProductionOrder> targets, MaterialRequest? request, bool refreshReadiness, CancellationToken ct)
    {
        if (request is not null)
        {
            Result<List<ProductionOrderRequest>> links = targets.Select(o => ProductionOrderRequest.Create(o.Id, request.Id)).Collect();
            if (links.IsFailure)
            {
                return links.Error;
            }

            db.ProductionOrderRequests.AddRange(links.Value!);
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

        if (refreshReadiness)
        {
            await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, kitchenId, OrganizationCalendar.Today(timeProvider), ct);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }

    /// <summary>FIX-2 (B2): each target's share of each missing product of the purchase order - pro-rata by the order's
    /// own requirement of that product (its lines' <c>ActualQty</c>), the remainder on the last order
    /// (<see cref="ProductionOrderPurchaseShare.Split"/>, the same rule the FIX2Costing backfill used). A single-order
    /// release (the quick production request) gets the whole quantity.</summary>
    private async Task<Result> AddPurchaseSharesAsync(
        IReadOnlyList<ProductionOrder> targets, IReadOnlyList<ProductionOrderLine> newLines, IReadOnlyList<IngredientAvailability> missing,
        Guid purchaseOrderId, CancellationToken ct)
    {
        Guid[] existingIds = [.. targets.Select(o => o.Id).Except(newLines.Select(l => l.OrderId))];
        List<ProductionOrderLine> lines = [.. newLines];
        if (existingIds.Length > 0)
        {
            // KX (X-D15): an adopted order's extra lines are not part of the plan's purchase.
            lines.AddRange(await db.ProductionOrderLines.Where(l => existingIds.Contains(l.OrderId) && !l.IsExtra).ToListAsync(ct));
        }

        List<ProductionOrder> ordered = [.. targets.OrderBy(o => o.Number, StringComparer.Ordinal)];
        foreach (IngredientAvailability line in missing)
        {
            List<(Guid OrderId, decimal Requirement)> requirements = [.. ordered.Select(o =>
                (o.Id, lines.Where(l => l.OrderId == o.Id && l.ProductId == line.ProductId).Sum(l => l.ActualQty)))];
            // FIX-4 (M3): a row for EVERY target order, 0 included - "no rows" must mean "the PO has no shares", never
            // "this order needs none of it" (that order's report used to show the whole PO).
            foreach ((Guid orderId, decimal share) in ProductionOrderPurchaseShare.Split(line.Missing, requirements))
            {
                Result<ProductionOrderPurchaseShare> shareRow = ProductionOrderPurchaseShare.Create(orderId, purchaseOrderId, line.ProductId, share).AddTo(db.ProductionOrderPurchaseShares);
                if (shareRow.IsFailure)
                {
                    return shareRow.Error;
                }
            }
        }

        return Result.Success();
    }

    private Guid RaisePurchase(
        ProductionPlan plan, IReadOnlyList<ProductionOrder> targets, IReadOnlyList<IngredientAvailability> missing, Guid storeId, string purchaseSource)
    {
        var purchaseOrderId = Guid.CreateVersion7();
        plan.LinkPurchaseOrder(purchaseOrderId);
        ProductionOrder? single = targets.Count == 1 ? targets[0] : null;
        db.Outbox().Enqueue(new KitchenPurchaseRequested(
            Guid.CreateVersion7(), timeProvider.GetUtcNow(), purchaseOrderId, plan.KitchenId, storeId, purchaseSource,
            single?.Id, plan.Id, single?.MealId, single?.Servings,
            [.. missing.Select(l => new KitchenPurchaseRequestedLine(l.ProductId, l.Missing))]));
        return purchaseOrderId;
    }
}

/// <summary>P13 (KS-A2), shared by the release and KX's extra purchases: the chosen store must be one of the kitchen's
/// active stores; with none chosen, the kitchen's only store. Legacy mode (the kitchen has no store): the PO warehouse must
/// be given and be an active main warehouse. Otherwise <c>Production.StoreRequired</c> (400).</summary>
internal static class KitchenPurchaseStore
{
    public static async Task<Result<Guid>> ResolveAsync(
        IKitchenStoreStockReader stores, IWarehouseDirectory warehouses, Guid kitchenId, Guid? storeWarehouseId, CancellationToken ct)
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
