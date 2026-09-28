using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Kitchen.Application.Features.Meals;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Domain.Costing;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Costing;

/// <summary>
/// Kitchen.Costing.View. MC-A2 (§5) «لوحة تكلفة الوجبات». Scope: the given season, else the Active season(s) of the
/// caller's kitchens (or of <c>kitchenId</c>). <b>Actual (C3)</b> per produced order = consumption at batch values + the
/// F7 estimate of unvalued donations (<c>EstimatedFullCost</c>) + the order's recorded extras; the <b>running actual per
/// serving</b> is servings-weighted: Σ cost ÷ Σ servings produced (never an average of per-order averages), plus the last 5
/// orders' per-serving cost for the trend. Running now = open orders at the calculator's per-meal cost × servings.
/// Kitchen reads go through <c>ApplyKitchenScope</c>.
/// <para>
/// <b>FIX-2:</b> (B6) a meal's standard is <see cref="MealStandardAt"/> at each produced order's production date,
/// servings-weighted over the meal's orders - the same rule as R1 4b (cached per meal and date); (B2) an open order's
/// money still needed is its own share of its purchase order (<c>ProductionOrderPurchaseShares</c>; the whole PO only for
/// an order with no share rows), and nothing once the PO is no longer open; (B11) a quote with no season is left out.
/// </para>
/// </summary>
internal sealed class GetCostingDashboardHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IUnitCostEstimator estimator, ISupplierDirectory suppliers,
    IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
    : IQueryHandler<GetCostingDashboardQuery, CostingDashboard>
{
    public async Task<Result<CostingDashboard>> HandleAsync(GetCostingDashboardQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        if (query.KitchenId is { } kitchenId)
        {
            Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, kitchenId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<CostingDashboard>(scope.Error);
            }
        }

        IQueryable<Domain.Seasons.Season> seasonQuery = db.Seasons.ApplyKitchenScope(kitchenContext);
        seasonQuery = query.SeasonId is { } seasonId
            ? seasonQuery.Where(s => s.Id == seasonId)
            : seasonQuery.Where(s => s.Status == SeasonStatus.Active && (query.KitchenId == null || s.KitchenId == query.KitchenId));
        List<Guid> seasonIds = await seasonQuery.Select(s => s.Id).ToListAsync(ct);
        if (query.SeasonId is not null && seasonIds.Count == 0)
        {
            return Result.Failure<CostingDashboard>(SeasonErrors.NotFound);
        }

        var calculator = new MealCostCalculator(db, estimator, products);

        // Produced orders of the season(s).
        var produced = await db.ProductionOrders.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(o => o.SeasonId != null && seasonIds.Contains(o.SeasonId.Value) && o.Status == ProductionOrderStatus.Produced)
            .Join(db.MealBatches, o => o.Id, b => b.ProductionOrderId, (o, b) => new
            {
                o.Id,
                o.MealId,
                o.SponsorSupplierId,
                o.ProductionDate,
                o.CreatedAtUtc,
                Full = o.EstimatedFullCost ?? o.TotalCost,
                Unvalued = o.EstimatedUnvaluedValue ?? 0,
                Servings = b.ProducedQty,
            })
            .ToListAsync(ct);
        Guid[] producedIds = [.. produced.Select(o => o.Id)];
        Dictionary<Guid, decimal> extras = await db.ProductionOrderExtras.AsNoTracking()
            .Where(e => producedIds.Contains(e.OrderId))
            .GroupBy(e => e.OrderId).Select(g => new { g.Key, Sum = g.Sum(e => e.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        decimal Cost(Guid orderId, decimal full) => full + extras.GetValueOrDefault(orderId);

        Guid[] mealIds = [.. produced.Select(o => o.MealId).Distinct()];
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        // FIX-3 (C10): today's standards for the produced meals in one batch (the running orders' meals join below).
        Dictionary<Guid, MealStandardCostResult> standards = await calculator.StandardManyAsync(mealIds, 1, today, ct);

        // FIX-2 (B6): each produced order's standard at its production date (R1 4b's rule), cached per (meal, date).
        var standardAt = new MealStandardAt(db, calculator);
        await standardAt.PrefetchAsync(produced.Select(o => (o.MealId, o.ProductionDate ?? today)), ct);
        Dictionary<Guid, decimal?> orderStandard = [];
        foreach (var o in produced)
        {
            orderStandard[o.Id] = (await standardAt.GetAsync(o.MealId, o.ProductionDate ?? today, ct)).PerMeal;
        }

        decimal WeightedStandard(IEnumerable<Guid> orderIds, IReadOnlyDictionary<Guid, decimal> servingsById)
        {
            List<Guid> withStandard = [.. orderIds.Where(id => orderStandard[id] is not null)];
            decimal servings = withStandard.Sum(id => servingsById[id]);
            return servings > 0 ? Math.Round(withStandard.Sum(id => orderStandard[id]!.Value * servingsById[id]) / servings, 4) : 0;
        }

        var producedServings = produced.ToDictionary(o => o.Id, o => o.Servings);

        Dictionary<Guid, string> sponsorNames = await Sponsors.NamesAsync(suppliers, produced.Select(o => o.SponsorSupplierId), ct);
        List<CostingMealRow> mealRows = [.. produced.GroupBy(o => o.MealId).Select(g =>
        {
            decimal servings = g.Sum(o => o.Servings);
            decimal cost = g.Sum(o => Cost(o.Id, o.Full));
            decimal? actual = servings > 0 ? Math.Round(cost / servings, 4) : null;
            decimal standard = WeightedStandard(g.Select(o => o.Id), producedServings);
            return new CostingMealRow(
                g.Key, mealNames.GetValueOrDefault(g.Key) ?? string.Empty,
                [.. g.Where(o => o.SponsorSupplierId is not null).Select(o => Sponsors.Name(sponsorNames, o.SponsorSupplierId)!).Distinct()],
                g.Count(), servings, standard, actual,
                [.. g.OrderByDescending(o => o.ProductionDate).ThenByDescending(o => o.CreatedAtUtc).Take(5)
                    .Select(o => o.Servings > 0 ? Math.Round(Cost(o.Id, o.Full) / o.Servings, 4) : 0)],
                actual is { } a && standard > 0 ? Math.Round((a - standard) / standard * 100, 2) : null,
                standards[g.Key].PerMeal.UnpricedCount);
        }).OrderByDescending(r => r.Servings)];

        decimal totalServings = produced.Sum(o => o.Servings);
        decimal totalCost = produced.Sum(o => Cost(o.Id, o.Full));
        decimal? avgActual = totalServings > 0 ? Math.Round(totalCost / totalServings, 4) : null;
        decimal? standardPerServing = totalServings > 0 ? WeightedStandard(produced.Select(o => o.Id), producedServings) : null;
        var kpis = new CostingKpis(
            seasonIds, totalServings, avgActual, standardPerServing,
            avgActual is { } av && standardPerServing is > 0 ? Math.Round((av - standardPerServing.Value) / standardPerServing.Value * 100, 2) : null,
            mealRows.Count(r => r.UnpricedCount > 0),
            totalCost > 0 ? Math.Round(produced.Sum(o => o.Unvalued) / totalCost * 100, 2) : null);

        // Running now.
        var open = await db.ProductionOrders.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(o => (o.Status == ProductionOrderStatus.AwaitingPurchase || o.Status == ProductionOrderStatus.AwaitingMaterials || o.Status == ProductionOrderStatus.Ready)
                && (query.KitchenId == null || o.KitchenId == query.KitchenId)
                && (o.SeasonId == null || seasonIds.Contains(o.SeasonId.Value)))
            .OrderBy(o => o.Number)
            .Select(o => new { o.Id, o.Number, o.MealId, o.Status, o.Servings, o.PurchaseOrderId })
            .ToListAsync(ct);
        List<RunningOrderRow> running = [];
        Guid[] missingMeals = [.. open.Select(o => o.MealId).Distinct().Where(m => !standards.ContainsKey(m))];
        foreach ((Guid mealId, MealStandardCostResult standard) in await calculator.StandardManyAsync(missingMeals, 1, today, ct))
        {
            standards[mealId] = standard;
        }

        IReadOnlyDictionary<Guid, IReadOnlyList<PurchaseOrderLineRef>> linesByPo = await purchaseOrders.GetLinesManyAsync(
            [.. open.Where(o => o.PurchaseOrderId is not null).Select(o => o.PurchaseOrderId!.Value).Distinct()], ct);
        Guid[] openIds = [.. open.Select(o => o.Id)];
        ILookup<Guid, (Guid ProductId, decimal Qty)> openShares = (await db.ProductionOrderPurchaseShares.AsNoTracking()
                .Where(s => openIds.Contains(s.ProductionOrderId))
                .Select(s => new { s.ProductionOrderId, s.ProductId, s.MissingQty })
                .ToListAsync(ct))
            .ToLookup(s => s.ProductionOrderId, s => (s.ProductId, s.MissingQty));
        Guid[] openPoIds = [.. open.Where(o => o.PurchaseOrderId is not null).Select(o => o.PurchaseOrderId!.Value).Distinct()];
        HashSet<Guid> poStillOpen = openPoIds.Length == 0
            ? []
            : [.. (await purchaseOrders.GetAsync(openPoIds, ct)).Where(p => p.Status is "Draft" or "Sent" or "PartiallyReceived").Select(p => p.Id)];
        foreach (var order in open)
        {
            MealStandardCostResult standard = standards[order.MealId];

            decimal needed = 0;
            if (order.PurchaseOrderId is { } po && poStillOpen.Contains(po))
            {
                IReadOnlyList<PurchaseOrderLineRef> poLines = linesByPo.GetValueOrDefault(po) ?? [];

                // FIX-2 (B2): the order's own share of each line (the whole line when it has no share rows).
                var share = openShares[order.Id].ToDictionary(s => s.ProductId, s => s.Qty);
                needed = Math.Round(poLines.Sum(l =>
                {
                    decimal factor = share.Count == 0 ? 1 : l.Quantity > 0 ? share.GetValueOrDefault(l.ProductId) / l.Quantity : 0;
                    return Math.Max(0, l.Quantity - l.ReceivedQuantity) * factor * (l.EstimatedUnitCost ?? 0);
                }), 4);
            }

            running.Add(new RunningOrderRow(
                order.Id, order.Number, mealNames.GetValueOrDefault(order.MealId) ?? string.Empty, order.Status.ToString(), order.Servings,
                Math.Round(standard.PerMeal.Total * order.Servings, 4), standard.PerMeal.Total, needed));
        }

        // Cost drivers: the season's ingredient value per product (unvalued priced by E4).
        var consumption = await db.ProductionConsumption.AsNoTracking()
            .Where(c => producedIds.Contains(c.OrderId))
            .Select(c => new { c.ProductId, c.Quantity, c.UnitValue })
            .ToListAsync(ct);
        Guid[] consumedProducts = [.. consumption.Select(c => c.ProductId).Distinct()];
        IReadOnlyDictionary<Guid, UnitCostEstimate> estimates = consumedProducts.Length == 0
            ? new Dictionary<Guid, UnitCostEstimate>()
            : await estimator.EstimateAsync(consumedProducts, ct);
        var valueByProduct = consumption.GroupBy(c => c.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(c => c.Quantity * (c.UnitValue ?? estimates.GetValueOrDefault(g.Key)?.UnitCost ?? 0)));
        decimal ingredientTotal = valueByProduct.Values.Sum();

        // Price changes: each product's latest price vs the one before it.
        List<IngredientPrice> prices = await db.IngredientPrices.AsNoTracking().Where(p => p.IsActive && p.KitchenId == null).ToListAsync(ct);
        var changes = prices.GroupBy(p => p.ProductId).Where(g => g.Count() >= 2).Select(g =>
        {
            List<IngredientPrice> ordered = [.. g.OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.CreatedAtUtc)];
            return (Product: g.Key, New: ordered[0], Old: ordered[1]);
        }).ToList();
        Guid[] nameIds = [.. valueByProduct.Keys.Union(changes.Select(c => c.Product)).Distinct()];
        Dictionary<Guid, string> productNames = nameIds.Length == 0 ? [] : (await products.GetAsync(nameIds, ct)).ToDictionary(p => p.Id, p => p.NameAr);
        List<CostDriverRow> drivers = [.. valueByProduct.OrderByDescending(kv => kv.Value).Take(5).Select(kv => new CostDriverRow(
            kv.Key, productNames.GetValueOrDefault(kv.Key) ?? string.Empty, Math.Round(kv.Value, 4),
            ingredientTotal > 0 ? Math.Round(kv.Value / ingredientTotal * 100, 2) : 0))];
        List<PriceChangeRow> priceChanges = [];
        Dictionary<Guid, int> mealsByProduct = await MealStandardCostWriter.MealCountByProductAsync(db, [.. changes.Select(c => c.Product)], ct);
        foreach ((Guid Product, IngredientPrice New, IngredientPrice Old) change in changes)
        {
            decimal? pct = change.Old.UnitPrice > 0 ? Math.Round((change.New.UnitPrice - change.Old.UnitPrice) / change.Old.UnitPrice * 100, 2) : null;
            int affected = mealsByProduct.GetValueOrDefault(change.Product);
            priceChanges.Add(new PriceChangeRow(
                change.Product, productNames.GetValueOrDefault(change.Product) ?? string.Empty, change.Old.UnitPrice, change.New.UnitPrice,
                change.New.EffectiveFrom, pct, affected));
        }

        priceChanges = [.. priceChanges.OrderByDescending(p => Math.Abs(p.ChangePercent ?? 0)).Take(5)];

        // Quotes: open, accepted and converted in scope.
        List<DonationQuote> quotes = await db.DonationQuotes.AsNoTracking()
            // FIX-2 (B11): a quote with no season belongs to no season's dashboard.
            .Where(q => q.SeasonId != null && seasonIds.Contains(q.SeasonId.Value) && (query.KitchenId == null || q.KitchenId == query.KitchenId))
            .OrderByDescending(q => q.Number)
            .ToListAsync(ct);
        List<QuoteDashboardRow> quoteRows = [.. quotes
            .Where(q => QuoteReads.InScope(kitchenContext, q.KitchenId))
            .Select(q => (Quote: q, Status: q.EffectiveStatus(today)))
            .Where(x => x.Status is QuoteStatus.Draft or QuoteStatus.Sent or QuoteStatus.Accepted or QuoteStatus.Converted)
            .Select(x =>
            {
                var order = x.Quote.ProductionOrderId is { } oid ? produced.FirstOrDefault(o => o.Id == oid) : null;
                return new QuoteDashboardRow(
                    x.Quote.Id, x.Quote.Number, x.Status.ToString(), mealNames.GetValueOrDefault(x.Quote.MealId) ?? string.Empty, x.Quote.Servings,
                    x.Quote.Total, x.Quote.AgreedAmount, order is null ? null : Cost(order.Id, order.Full));
            })];

        return Result.Success(new CostingDashboard(kpis, mealRows, running, drivers, priceChanges, quoteRows));
    }
}
