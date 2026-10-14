using System.Globalization;
using BuildingBlocks;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Application.Features.Planning;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Reports;

/// <summary>
/// SE-A3 (R1, §4): builds the production cost report for one order - the ONE builder behind the order report,
/// the plan report (one per order, summed) and the CSV export. Every kitchen read goes through
/// <c>ApplyKitchenScope</c>; the caller has already scope-checked the order's kitchen. Inventory, Suppliers and HR
/// data come through their Contracts (batches, E4 estimates, purchase orders and receipts, names).
/// <para>
/// <b>Cost (§4):</b> valued cost = Σ consumed qty × batch unit value (<c>ProductionConsumption</c>); the unvalued
/// quantity is priced by the E4 estimate. For a produced order the totals are the F7 snapshot taken at produce
/// (<see cref="ProductionOrder.EstimatedFullCost"/>); the per-line estimate shows the current estimate for reference.
/// A not-yet-produced order has no consumption, so its cost section is zero and §5's money still needed carries the
/// estimate.
/// </para>
/// <para>
/// <b>FIX-2:</b> (B1) §5 variance = valued received qty × (actual − estimate), budgeted = ordered × estimate; (B2) §5 is
/// this order's share of the purchase order (<c>ProductionOrderPurchaseShares</c>), the whole PO only when the PO has no
/// share rows at all (FIX-4 M3); (B3) a produced order's per-product estimates are the ones frozen on its consumption rows; (B4) "created" is
/// the order's <c>CreatedAtUtc</c>, and an order with only the SE-A2 migrated history row has no durations. FIX-5: the
/// cost section <see cref="ProductionReport.MealCost"/> is <see cref="Costing.BatchMealCostCalculator"/>. Money is redacted
/// by the handler (D2), not here. API-POLISH (R-1): the timeline's status notes and the consumed batches' <c>(none)</c>
/// placeholder are mapped to Arabic here, on read, through <see cref="KitchenSystemNotes"/>; the incomplete-timeline test
/// still reads the stored note.
/// </para>
/// </summary>
internal sealed class ProductionReportBuilder(
    KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IBatchDirectory batches, IUnitCostEstimator estimator,
    ISupplierDirectory suppliers, IPurchaseOrderDirectory purchaseOrders, IEmployeeDirectory employees, IIngredientValueSource values,
    TimeProvider timeProvider)
{
    public async Task<ProductionReport?> BuildAsync(Guid orderId, CancellationToken ct)
    {
        ProductionOrder? order = await db.ProductionOrders.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
        {
            return null;
        }

        Meal meal = await db.Meals.AsNoTracking().FirstAsync(m => m.Id == order.MealId, ct);
        string kitchenName = await db.Kitchens.Where(k => k.Id == order.KitchenId).Select(k => k.NameAr).FirstAsync(ct);
        var plan = order.PlanLineId is { } lineId
            ? await db.ProductionPlanLines.Where(l => l.Id == lineId)
                .Join(db.ProductionPlans.ApplyKitchenScope(kitchenContext), l => l.PlanId, p => p.Id, (l, p) => new { p.Id, p.Number, p.PlanDate })
                .FirstOrDefaultAsync(ct)
            : null;
        string? seasonName = order.SeasonId is { } seasonId
            ? await db.Seasons.ApplyKitchenScope(kitchenContext).Where(s => s.Id == seasonId).Select(s => s.NameAr).FirstOrDefaultAsync(ct)
            : null;

        MealBatch? batch = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(b => b.ProductionOrderId == order.Id, ct);
        List<ProductionOrderLine> lines = await db.ProductionOrderLines.AsNoTracking().Where(l => l.OrderId == order.Id).ToListAsync(ct);
        List<ProductionConsumption> consumption = await db.ProductionConsumption.AsNoTracking().Where(c => c.OrderId == order.Id).ToListAsync(ct);
        var recipe = (await db.RecipeIngredients.AsNoTracking().Where(i => i.MealId == meal.Id).ToListAsync(ct))
            .GroupBy(i => i.ProductId).ToDictionary(g => g.Key, g => g.Sum(i => i.QuantityPerYield));

        Guid[] productIds = [.. lines.Select(l => l.ProductId).Union(consumption.Select(c => c.ProductId)).Distinct()];
        var productRefs = (await products.GetAsync(productIds, ct)).ToDictionary(p => p.Id);
        var batchRefs = (await batches.GetAsync([.. consumption.Select(c => c.SourceBatchId).Distinct()], ct)).ToDictionary(b => b.Id);
        IReadOnlyDictionary<Guid, UnitCostEstimate> estimates = await estimator.EstimateAsync(productIds, ct);

        // §5 purchase: the order's purchase order (KS/SE) with estimated vs actual.
        PurchaseOrderRef? po = order.PurchaseOrderId is { } poId ? (await purchaseOrders.GetAsync([poId], ct)).FirstOrDefault() : null;
        IReadOnlyList<PurchaseOrderLineRef> poLines = po is null ? [] : await purchaseOrders.GetLinesAsync(po.Id, ct);
        IReadOnlyList<PurchaseOrderReceiptRef> poReceipts = po is null ? [] : await purchaseOrders.GetReceiptsAsync(po.Id, ct);
        Guid[] allProductIds = [.. productIds.Union(poLines.Select(l => l.ProductId)).Distinct()];
        foreach (ProductRef extra in await products.GetAsync([.. allProductIds.Where(p => !productRefs.ContainsKey(p))], ct))
        {
            productRefs[extra.Id] = extra;
        }

        string Name(Guid productId) => productRefs.GetValueOrDefault(productId)?.NameAr ?? string.Empty;

        // Requests and deliveries linked to the order (SE-A2 links).
        var requests = await db.ProductionOrderRequests.Where(l => l.ProductionOrderId == order.Id)
            .Join(db.MaterialRequests.ApplyKitchenScope(kitchenContext), l => l.MaterialRequestId, r => r.Id,
                (l, r) => new { r.Id, r.Number, r.Purpose, r.Status, r.CreatedAtUtc })
            .ToListAsync(ct);
        Guid[] requestIds = [.. requests.Select(r => r.Id)];
        var deliveries = await db.KitchenDeliveries.ApplyKitchenScope(kitchenContext)
            .Where(d => d.RequestId != null && requestIds.Contains(d.RequestId.Value))
            .Select(d => new { d.Id, d.Number, d.Status, d.CreatedAtUtc, d.UpdatedAtUtc })
            .ToListAsync(ct);
        Guid[] deliveryIds = [.. deliveries.Select(d => d.Id)];
        var receivedBy = await db.KitchenStockTransactions.ApplyKitchenScope(kitchenContext)
            .Where(t => deliveryIds.Contains(t.SourceDocumentId))
            .Select(t => new { t.SourceDocumentId, t.EmployeeId })
            .Distinct()
            .ToListAsync(ct);

        List<ProductionOrderStatusHistory> history = await db.ProductionOrderStatusHistory.AsNoTracking()
            .Where(h => h.OrderId == order.Id).OrderBy(h => h.AtUtc).ThenBy(h => h.Id).ToListAsync(ct);

        // §2 meals out of the batch.
        decimal distributed = 0;
        List<WasteByReason> wasted = [];
        List<DocumentRef> distributionDocs = [];
        if (batch is not null)
        {
            var allocations = await db.MealDistributionAllocations
                .Where(a => a.MealBatchId == batch.Id)
                .Join(db.MealDistributionLines, a => a.LineId, l => l.Id, (a, l) => new { a.Qty, l.DistributionId })
                .Join(db.MealDistributions.ApplyKitchenScope(kitchenContext), x => x.DistributionId, d => d.Id,
                    (x, d) => new { x.Qty, d.Id, d.Number, d.Status })
                .ToListAsync(ct);
            distributed = allocations.Where(a => a.Status == DocumentStatus.Confirmed).Sum(a => (decimal)a.Qty);
            distributionDocs = [.. allocations.GroupBy(a => new { a.Id, a.Number, a.Status }).OrderBy(g => g.Key.Number)
                .Select(g => new DocumentRef(g.Key.Id, g.Key.Number, "MealDistribution", g.Key.Status.ToString()))];
            wasted = [.. (await db.MealWaste.ApplyKitchenScope(kitchenContext).Where(w => w.MealBatchId == batch.Id)
                    .Select(w => new { w.Reason, w.Quantity }).ToListAsync(ct))
                .GroupBy(w => w.Reason).OrderBy(g => g.Key)
                .Select(g => new WasteByReason(g.Key.ToString(), g.Sum(w => w.Quantity)))];
        }

        // Names: sponsor, batch suppliers, employees.
        Guid?[] supplierIds = [order.SponsorSupplierId, .. batchRefs.Values.Select(b => b.SupplierId)];
        Dictionary<Guid, string> supplierNames = await Meals.Sponsors.NamesAsync(suppliers, supplierIds, ct);
        Guid[] staffIds = await db.KitchenStaff.Where(s => s.KitchenId == order.KitchenId).Select(s => s.EmployeeId).ToArrayAsync(ct);
        Guid[] employeeIds = [.. history.Where(h => h.EmployeeId is not null).Select(h => h.EmployeeId!.Value)
            .Union(receivedBy.Select(r => r.EmployeeId)).Union(staffIds).Distinct()];
        Dictionary<Guid, string> employeeNames = employeeIds.Length == 0
            ? []
            : (await employees.GetAsync(employeeIds, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
        PersonRef? Person(Guid? id) => id is { } e ? new PersonRef(e, employeeNames.GetValueOrDefault(e) ?? string.Empty) : null;

        bool isFinal = order.Status is ProductionOrderStatus.Produced or ProductionOrderStatus.Cancelled;
        var header = new ProductionReportHeader(
            order.Id, order.Number, plan?.Id, plan?.Number, meal.Id, meal.NameAr, order.KitchenId, kitchenName, order.SeasonId, seasonName,
            order.SponsorSupplierId, Meals.Sponsors.Name(supplierNames, order.SponsorSupplierId), plan?.PlanDate, order.ProductionDate,
            order.Status.ToString(), isFinal);

        var quantities = new ProductionReportQuantities(
            order.Servings, meal.YieldServings, RecipeRequirement.Batches(order.Servings, meal.YieldServings), batch?.ProducedQty,
            distributed, wasted.Sum(w => w.Quantity), wasted, batch?.RemainingQty);

        List<ProductionReportIngredient> ingredients = [.. productIds.Select(p =>
        {
            decimal planned = lines.Where(l => l.ProductId == p).Sum(l => l.PlannedQty);
            List<ProductionConsumption> used = [.. consumption.Where(c => c.ProductId == p)];
            decimal actual = order.Status == ProductionOrderStatus.Produced ? used.Sum(c => c.Quantity) : lines.Where(l => l.ProductId == p).Sum(l => l.ActualQty);
            return new ProductionReportIngredient(
                p, Name(p), productRefs.GetValueOrDefault(p)?.UnitNameAr, recipe.GetValueOrDefault(p), planned, actual, actual - planned,
                planned == 0 ? null : Math.Round((actual - planned) / planned * 100, 2),
                [.. used.GroupBy(c => c.SourceBatchId).Select(g =>
                {
                    BatchRef? b = batchRefs.GetValueOrDefault(g.Key);
                    return new ConsumedBatch(
                        g.Key, KitchenSystemNotes.Batch(b?.BatchNumber) ?? string.Empty, b?.SupplierId, Meals.Sponsors.Name(supplierNames, b?.SupplierId), b?.ExpiryDate,
                        g.Sum(c => c.Quantity), g.First().UnitValue);
                })]);
        }).OrderBy(i => i.ProductNameAr, StringComparer.Ordinal)];

        // FIX-3 (C10, rev R15): the cost (§4) and money (§5) arithmetic is ProductionReportMath - shared with the set-based
        // plan report, so a plan row always equals this report (FIX-2 B1/B2/B3 live there).
        decimal? produced = batch?.ProducedQty;
        ProductionReportCost cost = ProductionReportMath.Cost(order, productIds, consumption, estimates, produced, Name);
        List<ProductionReportCostLine> costLines = [.. cost.Lines];
        decimal full = cost.EstimatedFullCost ?? 0;

        // FIX-2 (B2): this order's share of each PO line. FIX-4 (M3): the whole PO only when the PO has no share rows at all.
        var poShares = po is null
            ? []
            : await db.ProductionOrderPurchaseShares.AsNoTracking()
                .Where(s => s.PurchaseOrderId == po.Id)
                .Select(s => new { s.ProductionOrderId, s.ProductId, s.MissingQty })
                .ToListAsync(ct);
        var shares = poShares.Where(s => s.ProductionOrderId == order.Id).ToDictionary(s => s.ProductId, s => s.MissingQty);
        ProductionReportMoney money = ProductionReportMath.Money(po, poLines, shares, poShares.Count > 0, Name);

        // §6 timeline: status history + request/delivery/purchase steps.
        List<ProductionTimelineEvent> events = [.. history.Select(h => new ProductionTimelineEvent(
            h.AtUtc, "Status", null, h.FromStatus?.ToString(), h.ToStatus.ToString(), h.EmployeeId,
            h.EmployeeId is { } e ? employeeNames.GetValueOrDefault(e) : null, KitchenSystemNotes.Note(h.Note)))];
        events.AddRange(requests.Select(r => new ProductionTimelineEvent(r.CreatedAtUtc, "RequestSubmitted", r.Number, null, r.Purpose.ToString(), null, null, null)));
        events.AddRange(deliveries.Select(d => new ProductionTimelineEvent(d.CreatedAtUtc, "DeliveryIssued", d.Number, null, null, null, null, null)));
        events.AddRange(deliveries.Where(d => d.Status == KitchenDeliveryStatus.Received && d.UpdatedAtUtc is not null).Select(d =>
        {
            Guid? by = receivedBy.FirstOrDefault(r => r.SourceDocumentId == d.Id)?.EmployeeId;
            return new ProductionTimelineEvent(d.UpdatedAtUtc!.Value, "DeliveryReceived", d.Number, null, null, by, by is { } e ? employeeNames.GetValueOrDefault(e) : null, null);
        }));
        if (po?.SentAtUtc is { } sent)
        {
            events.Add(new ProductionTimelineEvent(sent, "PurchaseSent", po.Number, null, null, null, null, null));
        }

        if (po?.ReceivedAtUtc is { } poReceived)
        {
            events.Add(new ProductionTimelineEvent(poReceived, "PurchaseReceived", po.Number, null, null, null, null, null));
        }

        events = [.. events.OrderBy(e => e.AtUtc).ThenBy(e => e.Kind, StringComparer.Ordinal)];
        // FIX-2 (B4): created = the order's own creation; an order whose only history is the SE-A2 migrated row
        // (FromStatus null, note "migrated") has no real steps - its timeline is incomplete and has no durations. The
        // stored note is compared (API-POLISH: the events above carry its Arabic label).
        bool incomplete = history.Count == 1 && history[0].FromStatus is null && history[0].Note == KitchenSystemNotes.Migrated;
        DateTime? created = order.CreatedAtUtc;
        DateTime? released = history.FirstOrDefault(h => h.FromStatus == ProductionOrderStatus.Draft
            && h.ToStatus is ProductionOrderStatus.AwaitingMaterials or ProductionOrderStatus.AwaitingPurchase)?.AtUtc;
        DateTime? ready = history.LastOrDefault(h => h.ToStatus == ProductionOrderStatus.Ready)?.AtUtc;
        DateTime? producedAt = history.LastOrDefault(h => h.ToStatus == ProductionOrderStatus.Produced)?.AtUtc ?? batch?.ProducedAtUtc;
        ProductionReportTime time = incomplete
            ? new ProductionReportTime(events, null, null, null, null, null, batch?.ProducedAtUtc, batch?.UseByUtc, TimelineIncomplete: true)
            : new ProductionReportTime(
                events, Hours(released, ready), Hours(po?.SentAtUtc, po?.ReceivedAtUtc), Hours(ready, producedAt), Hours(created, producedAt),
                batch is null ? null : Hours(batch.ProducedAtUtc, batch.UseByUtc), batch?.ProducedAtUtc, batch?.UseByUtc);

        var people = new ProductionReportPeople(
            Person(history.FirstOrDefault(h => h.FromStatus == ProductionOrderStatus.Draft && h.ToStatus != ProductionOrderStatus.Cancelled
                && h.ToStatus != ProductionOrderStatus.Produced)?.EmployeeId),
            [.. receivedBy.Select(r => r.EmployeeId).Distinct().Select(e => Person(e)!)],
            Person(history.LastOrDefault(h => h.ToStatus == ProductionOrderStatus.Produced)?.EmployeeId),
            Person(history.LastOrDefault(h => h.ToStatus == ProductionOrderStatus.Cancelled)?.EmployeeId),
            [.. staffIds.Select(e => Person(e)!).OrderBy(p => p.NameAr, StringComparer.Ordinal)]);

        var documents = new ProductionReportDocuments(
            [.. requests.OrderBy(r => r.Number).Select(r => new DocumentRef(r.Id, r.Number, $"MaterialRequest:{r.Purpose}", r.Status.ToString()))],
            [.. deliveries.OrderBy(d => d.Number).Select(d => new DocumentRef(d.Id, d.Number, "KitchenDelivery", d.Status.ToString()))],
            po is null ? [] : [new DocumentRef(po.Id, po.Number, "PurchaseOrder", po.Status)],
            [.. poReceipts.Select(r => new DocumentRef(r.Id, r.Number, "StockReceipt", r.Status))],
            batch is null ? null : new DocumentRef(batch.Id, order.Number, "MealBatch", null),
            distributionDocs);

        // FIX-5: R1's cost section is the batch meal cost - the same calculator as /meal-cost (MC-A1's 4b and MC-A2's 4c
        // quote comparison were removed with the costing module).
        MealCost? mealCost = (await new Costing.BatchMealCostCalculator(db, kitchenContext, values, estimator, products, employees, timeProvider)
            .ComputeManyAsync([order.Id], ct)).GetValueOrDefault(order.Id);

        // KX (FR-017.15): the extras section - null when the order has none (R4: a pre-KX order's JSON is unchanged).
        List<ProductionExtra> extras = await db.ProductionExtras.AsNoTracking()
            .Where(e => e.ProductionOrderId == order.Id).OrderBy(e => e.Number).ToListAsync(ct);
        List<ProductionReportExtra>? extraRows = null;
        if (extras.Count > 0)
        {
            Guid[] extraPoIds = [.. extras.Where(e => e.PurchaseOrderId is not null).Select(e => e.PurchaseOrderId!.Value).Distinct()];
            Dictionary<Guid, string> extraPoNumbers = extraPoIds.Length == 0
                ? []
                : (await purchaseOrders.GetAsync(extraPoIds, ct)).ToDictionary(p => p.Id, p => p.Number);
            var extraProducts = (await products.GetAsync([.. extras.Select(e => e.ProductId).Distinct()], ct)).ToDictionary(p => p.Id);
            extraRows = [.. extras.Select(e => new ProductionReportExtra(
                e.Id, e.Number, e.ProductId, extraProducts.GetValueOrDefault(e.ProductId)?.NameAr ?? string.Empty,
                extraProducts.GetValueOrDefault(e.ProductId)?.UnitNameAr, e.Kind.ToString(), e.Quantity, e.ReasonCategory.ToString(),
                e.ReasonText, e.Charge.ToString(), e.FromKitchenQty, e.FromStoreQty, e.ToPurchaseQty, e.EstimatedValue, e.Status.ToString(),
                e.SourceStatus?.ToString(), e.PurchaseOrderId is { } xp ? extraPoNumbers.GetValueOrDefault(xp) : null))];
        }

        return new ProductionReport(header, quantities, ingredients, cost, money, time, people, documents, mealCost, extraRows);
    }

    private static decimal? Hours(DateTime? from, DateTime? to) =>
        from is { } f && to is { } t && t >= f ? Math.Round((decimal)(t - f).TotalHours, 2) : null;
}
