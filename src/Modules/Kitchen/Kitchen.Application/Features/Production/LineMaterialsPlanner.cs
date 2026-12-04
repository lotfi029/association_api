using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Masters;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>PWK: one item of one line - needed, from the kitchen store's extra, from the line's warehouse, used, on order, to buy.</summary>
internal sealed record LineItemPlan(Guid ItemId, decimal Needed, decimal FromStore, decimal FromWarehouse, decimal Consumed, decimal OnOrder, decimal ToBuy);

/// <summary>
/// PWK D6: the ONE materials split of a line. An approved line reads its own ingredients; a Draft line its recipe version
/// (<see cref="RecipeVersion.Requirement"/>), planned after every approved line (<see cref="LineReadiness.AllocateAsync"/>, so the
/// store's extra goes first approved, first served). What the store doesn't cover comes from the line's warehouse (a Draft line:
/// as much as it holds now; an approved line: what approval moved), the rest is to buy.
/// </summary>
internal static class LineMaterialsPlanner
{
    public static async Task<Result<IReadOnlyList<LineItemPlan>>> BuildAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ProductionLine line, Guid storeWarehouseId, CancellationToken ct)
    {
        List<(Guid LineId, IReadOnlyDictionary<Guid, decimal> Requirement)> extras = [];
        bool draft = line.Status == ProductionLineStatus.Draft;
        if (draft)
        {
            RecipeVersion? version = await db.RecipeVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == line.RecipeVersionId, ct);
            if (version is null)
            {
                return RecipeErrors.NotFound;
            }

            List<RecipeVersionIngredient> recipe = await db.RecipeVersionIngredients.AsNoTracking().Where(i => i.VersionId == version.Id).ToListAsync(ct);
            extras.Add((line.Id, recipe.GroupBy(i => i.ItemId).ToDictionary(g => g.Key, g => version.Requirement(g.Sum(r => r.StockQty), line.PlannedServings))));
        }

        Dictionary<Guid, LineSupplyState> states = await LineReadiness.AllocateAsync(db, stock, purchaseOrders, storeWarehouseId, extras, ct);
        if (!states.TryGetValue(line.Id, out LineSupplyState? state))
        {
            return Result.Success<IReadOnlyList<LineItemPlan>>([]);
        }

        List<Guid> itemIds = [.. state.Items.Select(i => i.ItemId)];
        Dictionary<Guid, decimal> fromWarehouse;
        if (draft)
        {
            fromWarehouse = line.WarehouseId is { } wh && wh != storeWarehouseId
                ? (await stock.GetWarehouseBalancesAsync(itemIds, ct)).Where(b => b.WarehouseId == wh).ToDictionary(b => b.ItemId, b => b.Qty)
                : [];
        }
        else
        {
            fromWarehouse = await db.LineMaterialMovements.AsNoTracking()
                .Where(m => m.LineId == line.Id && m.Kind == LineMaterialKind.Received && m.SourceType == ApproveProductionLineHandler.ApprovalRefType)
                .GroupBy(m => m.ItemId).Select(g => new { g.Key, Qty = g.Sum(m => m.Qty) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        }

        List<LineItemPlan> items = [];
        foreach (LineItemSupply i in state.Items)
        {
            decimal warehouse = draft ? Math.Min(i.Need, fromWarehouse.GetValueOrDefault(i.ItemId)) : fromWarehouse.GetValueOrDefault(i.ItemId);
            decimal store = Math.Max(0, i.Retained + i.FromShared - (draft ? 0 : warehouse));
            items.Add(new LineItemPlan(i.ItemId, i.Required, store, warehouse, i.Consumed, i.Pending, Math.Max(0, i.Need - (draft ? warehouse : 0))));
        }

        return items;
    }

    /// <summary>KD-8: the price of each item - the kitchen store's moving-average rate (&gt; 0), else the estimate.</summary>
    public static async Task<Dictionary<Guid, (decimal? Price, string Source)>> PricesAsync(
        IKitchenStockPosting stock, IUnitCostEstimator estimator, Guid storeWarehouseId, IReadOnlyCollection<Guid> itemIds, CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, decimal> rates = await stock.GetRatesAsync(storeWarehouseId, itemIds, ct);
        List<Guid> rest = [.. itemIds.Where(i => rates.GetValueOrDefault(i) <= 0)];
        IReadOnlyDictionary<Guid, UnitCostEstimate> estimates = rest.Count == 0 ? new Dictionary<Guid, UnitCostEstimate>() : await estimator.EstimateAsync(rest, ct);
        Dictionary<Guid, (decimal?, string)> result = [];
        foreach (Guid id in itemIds)
        {
            result[id] = rates.GetValueOrDefault(id) is > 0 and var r ? (r, PriceSources.Stock)
                : estimates.GetValueOrDefault(id)?.UnitCost is > 0 and var e ? (e, PriceSources.Estimate)
                : (null, PriceSources.None);
        }

        return result;
    }
}

/// <summary>The price source words (the web shows «مخزون» / «تقديري» / «بلا سعر»).</summary>
internal static class PriceSources
{
    public const string Stock = "Stock";
    public const string Estimate = "Estimate";
    public const string None = "None";
}

/// <summary>PWK: <c>GET /api/kitchen/production-lines/{id}/materials</c> - works on a Draft line too.</summary>
internal sealed class GetLineMaterialsHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, IUnitCostEstimator estimator,
    ICurrentUser currentUser) : IQueryHandler<GetLineMaterialsQuery, LineMaterialsView>
{
    public async Task<Result<LineMaterialsView>> HandleAsync(GetLineMaterialsQuery query, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(l => l.Id == query.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(ct);
        if (store is null)
        {
            return SupplyErrors.StoreMissing;
        }

        Result<IReadOnlyList<LineItemPlan>> plan = await LineMaterialsPlanner.BuildAsync(db, stock, purchaseOrders, line, store.WarehouseId, ct);
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        List<Guid> itemIds = [.. plan.Value!.Select(i => i.ItemId)];
        Dictionary<Guid, (decimal? Price, string Source)> prices = await LineMaterialsPlanner.PricesAsync(stock, estimator, store.WarehouseId, itemIds, ct);
        var names = (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        List<LineMaterialItem> items = [.. plan.Value
            .Select(i =>
            {
                decimal? price = prices.GetValueOrDefault(i.ItemId).Price;
                return new LineMaterialItem(
                    i.ItemId, names.GetValueOrDefault(i.ItemId), Round(i.Needed), Round(i.FromStore), Round(i.FromWarehouse), Round(i.Consumed),
                    Round(i.OnOrder), Round(i.ToBuy), price, price is { } p ? Math.Round(i.Needed * p, 2) : null);
            })
            .OrderBy(i => i.ItemNameAr, StringComparer.Ordinal)];
        var result = new LineMaterialsView(line.Id, line.Number, line.IsApproved, items, items.Any(i => i.Value is not null) ? items.Sum(i => i.Value ?? 0) : null);
        return CostVisibility.Redact(result, CostVisibility.Visible(currentUser));
    }

    private static decimal Round(decimal v) => Math.Round(v, 3);
}
