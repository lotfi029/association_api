using BuildingBlocks;
using BuildingBlocks.Allocation;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class ProduceProductionOrderValidator : AbstractValidator<ProduceProductionOrderCommand>
{
    public ProduceProductionOrderValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Production.Produce. R3: sets <c>ProductionDate</c> here, at the moment of
/// production - never a client-supplied create-time value. Locks the kitchen's own stock rows for
/// every ingredient product (raw SQL <c>FOR UPDATE</c>, in key order, avoiding a deadlock between
/// two concurrent Produce calls that touch overlapping products in different orders), then FEFO-
/// allocates each line against that locked snapshot. All-or-nothing: if even one line comes up
/// short, nothing is consumed and no ledger row is written for ANY line - the shortfall names every
/// product that was short, not just the first.</summary>
internal sealed class ProduceProductionOrderHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider, IUnitCostEstimator estimator,
    IPurchaseOrderDirectory purchaseOrders, IProductDirectory products)
    : ICommandHandler<ProduceProductionOrderCommand>
{
    public async Task<Result> HandleAsync(ProduceProductionOrderCommand command, CancellationToken ct = default)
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

        // FIX-1 (A8): producing creates a meal batch - a document - so it needs the kitchen's Active season (E3).
        Result season = await SeasonGuard.RequireActiveAsync(db, order.KitchenId, ct);
        if (season.IsFailure)
        {
            return season;
        }

        // KW-A (K7): a plan order waiting on (or refused) its materials can't be produced yet. FIX-1 (C5): nor one still
        // waiting on its purchase order.
        if (order.Status is ProductionOrderStatus.AwaitingMaterials or ProductionOrderStatus.MaterialsRejected or ProductionOrderStatus.AwaitingPurchase)
        {
            return Result.Failure(ProductionErrors.MaterialsNotReceived);
        }

        if (!order.CanProduce)
        {
            return Result.Failure(ProductionErrors.NotDraft);
        }

        // RV4 (KIT-L7, a KW correction): a Draft order belonging to a plan line (left by the legacy
        // generate-orders, which KW kept for compatibility) has never been through release, so its
        // materials were never requested or received. Release the plan first (R3 adopts it); only a manual
        // Draft order (no plan line) keeps Draft → Produce.
        if (order.Status == ProductionOrderStatus.Draft && order.PlanLineId is not null)
        {
            return Result.Failure(ProductionErrors.MaterialsNotReceived);
        }

        // KXF-3 (L3): recipe lines first, then the extra lines - FEFO serves the recipe before any extra draws on the same lots.
        List<ProductionOrderLine> lines = await db.ProductionOrderLines.Where(l => l.OrderId == order.Id)
            .OrderBy(l => l.IsExtra).ThenBy(l => l.Id).ToListAsync(ct);
        if (lines.Count == 0)
        {
            return Result.Failure(ProductionErrors.NoItems);
        }

        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == order.MealId, ct);
        if (meal is null)
        {
            return Result.Failure(ProductionErrors.MealNotFound);
        }

        DateOnly productionDate = OrganizationCalendar.Today(timeProvider);
        Guid[] productIds = [.. lines.Select(l => l.ProductId).Distinct()];

        // FIX-4 (m2): the kitchen's readiness lock first, so a Produce can never run in the middle of a readiness pass
        // (which reserves this same stock for other orders); PlanCompletion's later lock is re-entrant.
        await KitchenReadinessLock.AcquireAsync(db, order.KitchenId, ct);

        // KX (plan §3.5a, FR-017.11): an extra still waiting for approval blocks Produce - after the readiness lock, so an
        // extra created or approved concurrently is either seen here or waits for this produce to finish.
        List<string> pendingExtras = await db.ProductionExtras
            .Where(e => e.ProductionOrderId == order.Id && e.Status == ExtraStatus.PendingApproval)
            .OrderBy(e => e.Number).Select(e => e.Number).ToListAsync(ct);
        if (pendingExtras.Count > 0)
        {
            return Result.Failure(ProductionErrors.ExtrasPending(pendingExtras));
        }

        // KXF-2 (M2, F5): an APPROVED extra whose materials are still on their way blocks Produce too - otherwise a manual
        // Draft order (no readiness wait) would produce without it. On its way = a live Extra request with something still
        // to issue, or the extra's purchase order still open (read through Inventory's contract). KXF-4 (N1): a
        // PurchaseCancelled extra still blocks on an open request (its store part is still coming); only its PO condition is
        // skipped (nothing more comes from the cancelled PO - the kitchen reduces or cancels it). Read after the readiness
        // lock, beside the pending check.
        List<(Guid Id, string Number, Guid? PurchaseOrderId)> approvedExtras = [.. (await db.ProductionExtras
            .Where(e => e.ProductionOrderId == order.Id && e.Status == ExtraStatus.Approved)
            .Select(e => new { e.Id, e.Number, e.PurchaseOrderId, e.SourceStatus }).ToListAsync(ct))
            .Select(e => (e.Id, e.Number, e.SourceStatus == ExtraSourceStatus.PurchaseCancelled ? null : e.PurchaseOrderId))];
        if (approvedExtras.Count > 0)
        {
            Guid[] approvedIds = [.. approvedExtras.Select(e => e.Id)];
            HashSet<Guid> withOpenRequest = [.. await db.MaterialRequests
                .Where(r => r.SourceExtraId != null && approvedIds.Contains(r.SourceExtraId.Value)
                    && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued)
                    && db.MaterialRequestLines.Any(l => l.RequestId == r.Id && l.RequestedQty > l.IssuedQty))
                .Select(r => r.SourceExtraId!.Value).ToListAsync(ct)];
            Guid[] extraPos = [.. approvedExtras.Where(e => e.PurchaseOrderId != null).Select(e => e.PurchaseOrderId!.Value).Distinct()];
            HashSet<Guid> openPos = extraPos.Length == 0
                ? []
                : [.. (await purchaseOrders.GetAsync(extraPos, ct)).Where(p => PurchaseOrderStatuses.IsOpen(p.Status)).Select(p => p.Id)];
            List<string> outstanding = [.. approvedExtras
                .Where(e => withOpenRequest.Contains(e.Id) || e.PurchaseOrderId is { } po && openPos.Contains(po))
                .Select(e => e.Number).Order()];
            if (outstanding.Count > 0)
            {
                return Result.Failure(ProductionErrors.ExtrasOutstanding(outstanding));
            }
        }

        // KX: the extra lines' numbers, so a FEFO shortage names them (review note).
        Dictionary<Guid, string> extraNumbers = await db.ProductionExtras
            .Where(e => e.ProductionOrderId == order.Id && e.Status == ExtraStatus.Approved)
            .ToDictionaryAsync(e => e.Id, e => e.Number, ct);

        // Step 2: lock the kitchen's own stock rows for every ingredient product, in key order -
        // a real SELECT ... FOR UPDATE, not just the conditional-decrement's own implicit row
        // lock, since the allocation DECISION below reads a snapshot before any write happens.
        await db.Database
            .SqlQuery<Guid>(
                $"""
                SELECT "SourceBatchId" AS "Value" FROM kit."KitchenStock"
                WHERE "KitchenId" = {order.KitchenId} AND "ProductId" = ANY({productIds})
                ORDER BY "ProductId", "SourceBatchId", "WarehouseId"
                FOR UPDATE
                """)
            .ToListAsync(ct);

        var stockRows = await db.KitchenStock
            .Where(s => s.KitchenId == order.KitchenId && productIds.Contains(s.ProductId) && s.Quantity > 0)
            .Select(s => new { s.ProductId, s.SourceBatchId, s.WarehouseId, s.Quantity, s.ExpiryDate, s.FirstReceivedOn, s.UnitValue })
            .ToListAsync(ct);

        List<ProductionConsumption> consumptions = [];
        List<(ProductionConsumption Consumption, ProductionOrderLine Line)> byLine = [];
        List<ProductionOrderLine> shortLines = [];
        // KX: what is left of each lot after the lines allocated so far - an extra that increases a recipe ingredient is a
        // SECOND line of the same product, and both must not draw the same units (the KFIX-1/F1 shape).
        var left = stockRows
            .ToDictionary(s => (s.ProductId, s.SourceBatchId, s.WarehouseId), s => s.Quantity);

        foreach (ProductionOrderLine line in lines)
        {
            List<BatchAllocationCandidate> candidates =
            [
                .. stockRows.Where(s => s.ProductId == line.ProductId && left[(s.ProductId, s.SourceBatchId, s.WarehouseId)] > 0)
                    .Select(s => new BatchAllocationCandidate(s.SourceBatchId, s.ExpiryDate, s.FirstReceivedOn, left[(s.ProductId, s.SourceBatchId, s.WarehouseId)])),
            ];

            AllocationResult allocation = BatchAllocator.Allocate(candidates, line.ActualQty, productionDate);
            if (!allocation.IsSufficient)
            {
                shortLines.Add(line);
                continue;
            }

            foreach (BatchAllocationLine allocatedLine in allocation.Lines)
            {
                var row = stockRows.First(s => s.ProductId == line.ProductId && s.SourceBatchId == allocatedLine.BatchId
                    && left[(s.ProductId, s.SourceBatchId, s.WarehouseId)] >= allocatedLine.Quantity);
                left[(row.ProductId, row.SourceBatchId, row.WarehouseId)] -= allocatedLine.Quantity;
                Result<ProductionConsumption> consumptionResult = ProductionConsumption.Create(order.Id, line.ProductId, allocatedLine.BatchId, row.WarehouseId, allocatedLine.Quantity, row.UnitValue);
                if (consumptionResult.IsFailure)
                {
                    return consumptionResult.Error;
                }

                ProductionConsumption consumption = consumptionResult.Value!;
                if (line.ChargeToOverhead)
                {
                    consumption.MarkOverhead(); // KX (X-D19): consumed, kept out of the meal cost
                }

                consumptions.Add(consumption);
                byLine.Add((consumption, line));
            }
        }

        if (shortLines.Count > 0)
        {
            var names = (await products.GetAsync([.. shortLines.Select(l => l.ProductId).Distinct()], ct))
                .ToDictionary(p => p.Id, p => p.NameAr);
            List<string> shortProducts = [.. shortLines.Select(l =>
            {
                string name = $"«{names.GetValueOrDefault(l.ProductId, l.ProductId.ToString())}»";
                return l.ExtraId is { } extraId && extraNumbers.TryGetValue(extraId, out string? number) ? $"{name} ({number})" : name;
            })];
            return Result.Failure(ProductionErrors.InsufficientStockNamed(shortProducts));
        }

        // RV4 (KIT-M1): the stock is physically there, but part of it is reserved for OTHER Ready orders
        // (SE-A2 R1 / FIX-1 A4's free-stock rule). Producing on top of it used to leave a Ready order that
        // could never produce. Refused (409), never demoting anything (S1). The allocator only draws in-date
        // lots, and expired lots are never reserved, so free stock (in-date, minus other Ready orders'
        // lines) is the right bound.
        KitchenFreeStockSnapshot free = await KitchenFreeStock.ReadAsync(db, order.KitchenId, [order.Id], productionDate, ct);
        if (lines.GroupBy(l => l.ProductId).Any(g => g.Sum(l => l.ActualQty) > free.Free(g.Key)))
        {
            return Result.Failure(KitchenErrors.StockReserved);
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (ProductionConsumption consumption in consumptions)
        {
            bool decremented = await KitchenStockEngine.TryDecrementAsync(
                db, order.KitchenId, consumption.ProductId, consumption.SourceBatchId, consumption.WarehouseId, consumption.Quantity, ct);
            if (!decremented)
            {
                // Concurrency backstop: a movement landed in the gap between the FOR UPDATE lock
                // being released (end of the locking query, above) and this decrement. Fails
                // closed rather than applying a partial production. KW-A S1: a Ready order that
                // fails here stays Ready - there is no automatic demotion.
                return Result.Failure(ProductionErrors.InsufficientStock([consumption.ProductId]));
            }

            db.ProductionConsumption.Add(consumption);
            KitchenLedgerWriter.Record(
                db, order.KitchenId, consumption.ProductId, consumption.SourceBatchId, consumption.WarehouseId, -consumption.Quantity,
                KitchenStockTransactionType.Consumed, now, nameof(ProductionOrder), order.Id, employeeId);
        }

        // KX (C4/X-D19): TotalCost, ValuedQty and UnvaluedQty cover only what counts toward the meal - recipe lines and
        // extras charged to the production; overhead extras are consumed but reported only (OverheadCost).
        List<ProductionConsumption> mealRows = [.. consumptions.Where(c => !c.ChargeToOverhead)];
        decimal totalCost = mealRows.Where(c => c.UnitValue is not null).Sum(c => c.Quantity * c.UnitValue!.Value);
        decimal valuedQty = mealRows.Where(c => c.UnitValue is not null).Sum(c => c.Quantity);
        decimal unvaluedQty = mealRows.Where(c => c.UnitValue is null).Sum(c => c.Quantity);

        order.Produce(productionDate, totalCost, valuedQty, unvaluedQty);

        // SE-A3 (F7): snapshot the E4 estimate of the unvalued (donated) consumption now, so R1 stays stable if
        // catalogue prices change later. A product with no estimate adds nothing («بلا سعر»). FIX-2 (B3): the per-product
        // estimate is frozen too - on each unvalued consumption row (unit value + source) and the order's no-price count -
        // so R1's lines and the FIX-5 meal cost add up to the frozen totals after a price change.
        Guid[] unvaluedProducts = [.. consumptions.Where(c => c.UnitValue is null).Select(c => c.ProductId).Distinct()];
        IReadOnlyDictionary<Guid, UnitCostEstimate> estimates = unvaluedProducts.Length == 0
            ? new Dictionary<Guid, UnitCostEstimate>()
            : await estimator.EstimateAsync(unvaluedProducts, ct);
        foreach (ProductionConsumption consumption in consumptions.Where(c => c.UnitValue is null))
        {
            UnitCostEstimate? estimate = estimates.GetValueOrDefault(consumption.ProductId);
            consumption.FreezeEstimate(estimate?.UnitCost, estimate?.UnitCost is null
                ? ConsumptionEstimateSource.None
                : estimate.Source == UnitCostSources.Catalogue ? ConsumptionEstimateSource.Catalogue : ConsumptionEstimateSource.LastReceipt);
        }

        decimal estimatedUnvalued = mealRows
            .Where(c => c.UnitValue is null)
            .Sum(c => c.Quantity * (c.EstimatedUnitValue ?? 0));
        int unpricedCount = mealRows.Where(c => c.UnitValue is null && c.EstimatedUnitValue is null).Select(c => c.ProductId).Distinct().Count();
        order.SnapshotEstimates(estimatedUnvalued, unpricedCount);

        // KX (C4): the extras' share, at the same values as EstimatedFullCost (actual, else the frozen estimate) - the charged
        // ones are INSIDE TotalCost/EstimatedFullCost, the overhead ones outside both.
        static decimal Full(ProductionConsumption c) => c.Quantity * (c.UnitValue ?? c.EstimatedUnitValue ?? 0);
        decimal extrasCharged = byLine.Where(x => x.Line.IsExtra && !x.Line.ChargeToOverhead).Sum(x => Full(x.Consumption));
        decimal overhead = byLine.Where(x => x.Line.ChargeToOverhead).Sum(x => Full(x.Consumption));
        if (lines.Any(l => l.IsExtra))
        {
            order.SetExtrasCost(Math.Round(extrasCharged, 4), Math.Round(overhead, 4)); // null on an order with no extra (R4)
        }

        // D-KIT-15: full batches, not the raw ordered Servings.
        decimal scale = Math.Ceiling((decimal)order.Servings / meal.YieldServings);
        decimal producedQty = scale * meal.YieldServings;
        DateTime useByUtc = now.AddHours(meal.ShelfLifeHours);
        decimal? unitCost = valuedQty > 0 ? totalCost / producedQty : null;
        bool isPartiallyValued = unvaluedQty > 0;

        Result<MealBatch> mealBatchResult = MealBatch.Create(order.KitchenId, order.MealId, order.Id, now, useByUtc, producedQty, unitCost, isPartiallyValued);
        if (mealBatchResult.IsFailure)
        {
            return mealBatchResult.Error;
        }

        MealBatch mealBatch = mealBatchResult.Value!;
        mealBatch.CopySponsor(order.SponsorSupplierId); // KS-A2 (P2)
        db.MealBatches.Add(mealBatch);

        MealLedgerWriter.Record(db, mealBatch.Id, producedQty, MealTransactionType.Produced, now, nameof(ProductionOrder), order.Id, employeeId);

        await db.SaveChangesAsync(ct);

        // KW-A (R5): the plan closes itself after its last order is produced.
        await PlanCompletion.TryCloseAsync(db, kitchenContext, order.PlanLineId, ct);
        return Result.Success();
    }
}
