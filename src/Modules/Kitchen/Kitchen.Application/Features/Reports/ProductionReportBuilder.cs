using System.Globalization;
using BuildingBlocks;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Application.Features.Planning;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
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
/// this order's share of the purchase order (<c>ProductionOrderPurchaseShares</c>), the whole PO only for an order with no
/// share rows; (B3) a produced order's per-product estimates are the ones frozen on its consumption rows; (B4) "created" is
/// the order's <c>CreatedAtUtc</c>, and an order with only the SE-A2 migrated history row has no durations; (B6) the 4b
/// standard is <see cref="Costing.MealStandardAt"/>. Money is redacted by the handler (D2), not here.
/// </para>
/// </summary>
internal sealed class ProductionReportBuilder(
    KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IBatchDirectory batches, IUnitCostEstimator estimator,
    ISupplierDirectory suppliers, IPurchaseOrderDirectory purchaseOrders, IEmployeeDirectory employees, TimeProvider timeProvider)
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
                        g.Key, b?.BatchNumber ?? string.Empty, b?.SupplierId, Meals.Sponsors.Name(supplierNames, b?.SupplierId), b?.ExpiryDate,
                        g.Sum(c => c.Quantity), g.First().UnitValue);
                })]);
        }).OrderBy(i => i.ProductNameAr, StringComparer.Ordinal)];

        // FIX-2 (B3): a produced order's per-product estimate is the one frozen on its consumption rows at produce; the
        // live E4 estimate is only for open orders and for orders produced before FIX-2 (UnpricedCount null - documented).
        bool frozen = order.Status == ProductionOrderStatus.Produced && order.UnpricedCount is not null;
        List<ProductionReportCostLine> costLines = [.. productIds.Select(p =>
        {
            List<ProductionConsumption> used = [.. consumption.Where(c => c.ProductId == p)];
            decimal valuedQty = used.Where(c => c.UnitValue is not null).Sum(c => c.Quantity);
            decimal valuedCost = used.Where(c => c.UnitValue is not null).Sum(c => c.Quantity * c.UnitValue!.Value);
            List<ProductionConsumption> unvalued = [.. used.Where(c => c.UnitValue is null)];
            decimal unvaluedQty = unvalued.Sum(c => c.Quantity);
            if (frozen)
            {
                decimal frozenValue = unvalued.Sum(c => c.Quantity * (c.EstimatedUnitValue ?? 0));
                bool priced = unvalued.Count > 0 && unvalued.All(c => c.EstimatedUnitValue is not null);
                string source = unvalued.FirstOrDefault()?.EstimateSource switch
                {
                    ConsumptionEstimateSource.Catalogue => UnitCostSources.Catalogue,
                    ConsumptionEstimateSource.LastReceipt => UnitCostSources.LastReceipt,
                    _ => UnitCostSources.None,
                };
                return new ProductionReportCostLine(
                    p, Name(p), valuedQty, valuedCost, unvaluedQty, priced && unvaluedQty > 0 ? Math.Round(frozenValue / unvaluedQty, 4) : null,
                    source, frozenValue, IsFrozen: true);
            }

            UnitCostEstimate? estimate = estimates.GetValueOrDefault(p);
            return new ProductionReportCostLine(
                p, Name(p), valuedQty, valuedCost, unvaluedQty, estimate?.UnitCost, estimate?.Source ?? UnitCostSources.None,
                unvaluedQty * (estimate?.UnitCost ?? 0));
        }).OrderBy(c => c.ProductNameAr, StringComparer.Ordinal)];
        decimal valuedTotal = costLines.Sum(c => c.ValuedCost ?? 0);
        bool snapshot = order.Status == ProductionOrderStatus.Produced && order.EstimatedUnvaluedValue is not null;
        decimal estimatedUnvalued = snapshot ? order.EstimatedUnvaluedValue!.Value : costLines.Sum(c => c.EstimatedValue ?? 0);
        decimal full = snapshot ? order.EstimatedFullCost!.Value : valuedTotal + estimatedUnvalued;
        decimal? produced = batch?.ProducedQty;
        var cost = new ProductionReportCost(
            costLines, valuedTotal, costLines.Sum(c => c.UnvaluedQty), estimatedUnvalued, full,
            produced is > 0 ? Math.Round(valuedTotal / produced.Value, 4) : null,
            produced is > 0 ? Math.Round(full / produced.Value, 4) : null,
            frozen ? order.UnpricedCount!.Value : costLines.Count(c => c.UnvaluedQty > 0 && c.EstimateSource == UnitCostSources.None), snapshot);

        // FIX-2 (B2): this order's share of each PO line (the whole line only for an order with no share rows).
        Dictionary<Guid, decimal> shares = po is null
            ? []
            : await db.ProductionOrderPurchaseShares.AsNoTracking()
                .Where(s => s.ProductionOrderId == order.Id && s.PurchaseOrderId == po.Id)
                .ToDictionaryAsync(s => s.ProductId, s => s.MissingQty, ct);
        bool wholePo = po is not null && shares.Count == 0;
        bool poOpen = po?.Status is "Draft" or "Sent" or "PartiallyReceived";
        List<ProductionReportMoneyLine> moneyLines = [.. poLines
            .Where(l => wholePo || shares.GetValueOrDefault(l.ProductId) > 0)
            .Select(l =>
            {
                decimal share = wholePo ? l.Quantity : shares[l.ProductId];
                decimal factor = l.Quantity > 0 ? share / l.Quantity : 0;
                decimal valuedShare = Math.Round(l.ValuedReceivedQuantity * factor, 3);
                // FIX-2 (B1): budgeted = ordered × estimate; actual and variance only on the valued received quantity.
                decimal? budgeted = l.EstimatedUnitCost is { } e ? Math.Round(share * e, 4) : null;
                decimal? actual = l.ActualUnitValue is { } a ? Math.Round(valuedShare * a, 4) : null;
                decimal? variance = l.EstimatedUnitCost is { } est && l.ActualUnitValue is { } act ? Math.Round(valuedShare * (act - est), 4) : null;
                return new ProductionReportMoneyLine(
                    po!.Id, po.Number, l.ProductId, Name(l.ProductId), l.Quantity, l.ReceivedQuantity, l.EstimatedUnitCost, budgeted,
                    l.ActualUnitValue, actual, variance, share, valuedShare, budgeted, variance);
            })];
        decimal moneyStillNeeded = !poOpen ? 0 : poLines
            .Where(l => wholePo || shares.GetValueOrDefault(l.ProductId) > 0)
            .Sum(l => Math.Max(0, l.Quantity - l.ReceivedQuantity) * (l.Quantity > 0 ? (wholePo ? l.Quantity : shares[l.ProductId]) / l.Quantity : 0)
                * (l.EstimatedUnitCost ?? 0));
        var money = new ProductionReportMoney(
            moneyLines, moneyLines.Sum(m => m.Budgeted ?? 0), moneyLines.Sum(m => m.ActualValue ?? 0), moneyLines.Sum(m => m.Variance ?? 0),
            Math.Round(moneyStillNeeded, 4), wholePo);

        // §6 timeline: status history + request/delivery/purchase steps.
        List<ProductionTimelineEvent> events = [.. history.Select(h => new ProductionTimelineEvent(
            h.AtUtc, "Status", null, h.FromStatus?.ToString(), h.ToStatus.ToString(), h.EmployeeId,
            h.EmployeeId is { } e ? employeeNames.GetValueOrDefault(e) : null, h.Note))];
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
        // (FromStatus null, note "migrated") has no real steps - its timeline is incomplete and has no durations.
        bool incomplete = history.Count == 1 && history[0].FromStatus is null && history[0].Note == "migrated";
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

        ProductionReportPerMeal perMeal = await PerMealAsync(order, meal, batch?.ProducedQty, recipe, costLines, productRefs, ct);

        // MC-A2 (section 4c): the order came from a donation quote - quoted vs actual, per meal first.
        var quote = await db.DonationQuotes.AsNoTracking()
            .Where(q => q.ProductionOrderId == order.Id)
            .Select(q => new { q.Id, q.Number, q.Servings, q.PerMealTotal, q.Total, q.AgreedAmount })
            .FirstOrDefaultAsync(ct);
        ProductionReportQuoteComparison? quoteComparison = null;
        if (quote is not null)
        {
            decimal? quoteActualTotal = batch is null ? null : full + await db.ProductionOrderExtras.Where(e => e.OrderId == order.Id).SumAsync(e => e.Amount, ct);
            quoteComparison = new ProductionReportQuoteComparison(
                quote.Id, quote.Number, quote.Servings, quote.PerMealTotal, perMeal.MealTotalFull,
                perMeal.MealTotalFull is { } a ? Math.Round(a - quote.PerMealTotal, 4) : null,
                quote.Total, quoteActualTotal, quoteActualTotal is { } t ? Math.Round(t - quote.Total, 4) : null, quote.AgreedAmount);
        }

        return new ProductionReport(header, quantities, ingredients, cost, money, time, people, documents, perMeal, quoteComparison);
    }

    /// <summary>
    /// MC-A1 (R1 section 4b, C6): ONE meal first - per ingredient the recipe qty per meal (qty per yield ÷ yield), the
    /// actual qty per meal (used ÷ servings produced) and money per meal (actual valued, and the full estimate with the
    /// unvalued donated goods priced by E4); extras per meal (the order's recorded extras ÷ servings produced); the
    /// total; the standard per meal valid at the production date (the latest M3 snapshot on or before it, else the
    /// calculator on that date); then one recipe batch (× yield) with the rounding's extra servings.
    /// </summary>
    private async Task<ProductionReportPerMeal> PerMealAsync(
        ProductionOrder order, Meal meal, decimal? produced, Dictionary<Guid, decimal> recipe, List<ProductionReportCostLine> costLines,
        Dictionary<Guid, ProductRef> productRefs, CancellationToken ct)
    {
        int yield = meal.YieldServings;
        bool made = produced is > 0;
        decimal orderExtras = await db.ProductionOrderExtras.AsNoTracking().Where(e => e.OrderId == order.Id).SumAsync(e => e.Amount, ct);
        int batches = (int)RecipeRequirement.Batches(order.Servings, yield);
        decimal extrasPerMeal = Math.Round(orderExtras / (made ? produced!.Value : Math.Max(1, batches * yield)), 4);

        List<Guid> ids = [.. recipe.Keys.Union(costLines.Select(c => c.ProductId)).Distinct()];
        List<ProductionReportPerMealLine> lines = [.. ids.Select(p =>
        {
            ProductionReportCostLine? c = costLines.FirstOrDefault(x => x.ProductId == p);
            decimal? actualQty = made && c is not null ? Math.Round((c.ValuedQty + c.UnvaluedQty) / produced!.Value, 4) : null;
            decimal? moneyActual = made && c is not null ? Math.Round((c.ValuedCost ?? 0) / produced!.Value, 4) : null;
            bool unpriced = c is not null && c.UnvaluedQty > 0 && c.EstimatedUnitCost is null;
            decimal? moneyFull = made && c is not null && !unpriced ? Math.Round(((c.ValuedCost ?? 0) + (c.EstimatedValue ?? 0)) / produced!.Value, 4) : null;
            string source = c is null || c.UnvaluedQty == 0 ? "Actual" : unpriced ? "None" : "Estimated";
            ProductRef? product = productRefs.GetValueOrDefault(p);
            return new ProductionReportPerMealLine(
                p, product?.NameAr ?? string.Empty, product?.UnitNameAr, Math.Round(recipe.GetValueOrDefault(p) / yield, 4), actualQty, moneyActual, moneyFull, source);
        }).OrderBy(l => l.ProductNameAr, StringComparer.Ordinal)];

        decimal? totalActual = made ? lines.Sum(l => l.MoneyPerMealActual ?? 0) + extrasPerMeal : null;
        decimal? totalFull = made ? lines.Sum(l => l.MoneyPerMealFull ?? l.MoneyPerMealActual ?? 0) + extrasPerMeal : null;
        int unpricedCount = lines.Count(l => l.PriceSource == "None");
        string ingredientsText = string.Join("، ", lines.Select(l =>
            $"{l.ProductNameAr} {(l.ActualQtyPerMeal ?? l.RecipeQtyPerMeal).ToString("0.####", CultureInfo.InvariantCulture)} {l.UnitNameAr}".Trim()));

        // FIX-2 (B6): the standard at the production date - the snapshot, unless a price took effect after it (then live).
        DateOnly asOf = order.ProductionDate ?? OrganizationCalendar.Today(timeProvider);
        (decimal? standard, DateOnly? standardAsOf) = await new Costing.MealStandardAt(db, new Costing.MealCostCalculator(db, estimator, products))
            .GetAsync(meal.Id, asOf, ct);

        decimal? difference = totalFull is { } full && standard is { } std ? Math.Round(full - std, 4) : null;
        decimal? percent = difference is { } diff && standard is > 0 ? Math.Round(diff / standard.Value * 100, 2) : null;

        var batch = new ProductionReportBatchBlock(
            batches, yield, order.Servings, produced, produced is { } p ? p - order.Servings : null,
            [.. lines.Select(l => l with
            {
                RecipeQtyPerMeal = Math.Round(l.RecipeQtyPerMeal * yield, 4),
                ActualQtyPerMeal = l.ActualQtyPerMeal * yield,
                MoneyPerMealActual = l.MoneyPerMealActual * yield,
                MoneyPerMealFull = l.MoneyPerMealFull * yield,
            })],
            extrasPerMeal * yield, totalActual * yield, totalFull * yield);

        return new ProductionReportPerMeal(
            lines, extrasPerMeal, totalActual, totalFull, ingredientsText, standard, standardAsOf, difference, percent, unpricedCount,
            unpricedCount == 0 ? "Full" : "Partial", batch);
    }

    private static decimal? Hours(DateTime? from, DateTime? to) =>
        from is { } f && to is { } t && t >= f ? Math.Round((decimal)(t - f).TotalHours, 2) : null;
}
