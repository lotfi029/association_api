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

/// <summary>KD-1: one item of a request plan (stock units).</summary>
internal sealed record RequestItemPlan(
    Guid ItemId, decimal Needed, decimal Covered, decimal FromStore, decimal InWarehouses, decimal FromWarehouses, decimal ToBuy,
    IReadOnlyList<RequestMaterialWarehouse> Warehouses);

/// <summary>KD-1/KD-2: what one line takes from one warehouse.</summary>
internal sealed record LineTransferPart(Guid LineId, Guid WarehouseId, Guid ItemId, decimal Qty);

/// <summary>KD-1/KD-2: what one line still needs bought.</summary>
internal sealed record LinePurchasePart(Guid LineId, Guid ItemId, decimal Qty);

internal sealed record RequestPlan(
    Guid StoreWarehouseId, bool HasDraftLines, IReadOnlyList<RequestItemPlan> Items, IReadOnlyList<LineTransferPart> Transfers,
    IReadOnlyList<LinePurchasePart> Purchases);

/// <summary>
/// KD-1 (owner, 2026-12-01: "see materials before approving"): the ONE supply plan of a whole production request.
/// <list type="bullet">
/// <item>The request's open lines: an approved line from its own ingredients, a Draft line from its recipe version
/// (<see cref="RecipeVersion.Requirement"/>) - planned last, after every approved line of the kitchen
/// (<see cref="LineReadiness.AllocateAsync"/>, so free store stock goes FIFO as it will after approval).</item>
/// <item>Per line, its Need (what nothing covers) is taken from the warehouses, largest available first (available = balance −
/// what kitchens' transfer requests still wait to dispatch), each line after the previous one; the rest is to buy.</item>
/// </list>
/// The per-line parts are what approval turns into transfers and a purchase order (KD-2).
/// </summary>
internal static class RequestMaterialsPlanner
{
#pragma warning disable AMS0002 // the lines of a request the caller already loaded through ApplyKitchenScope (one kitchen)
    public static async Task<Result<RequestPlan>> BuildAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ProductionRequest request, CancellationToken ct)
    {
        KitchenStoreInfo? store = await stock.GetStoreAsync(request.KitchenId, ct);
        if (store is null)
        {
            return SupplyErrors.StoreMissing;
        }

        List<ProductionLine> lines = await db.ProductionLines.AsNoTracking()
            .Where(l => l.RequestId == request.Id && l.Status != ProductionLineStatus.Cancelled
                && l.Status != ProductionLineStatus.Produced && l.Status != ProductionLineStatus.ClosedShort)
            .ToListAsync(ct);
        List<ProductionLine> drafts = [.. lines.Where(l => l.Status == ProductionLineStatus.Draft).OrderBy(l => l.Number)];
        List<(Guid LineId, IReadOnlyDictionary<Guid, decimal> Requirement)> extras = [];
        if (drafts.Count > 0)
        {
            List<Guid> versionIds = [.. drafts.Select(l => l.RecipeVersionId).Distinct()];
            Dictionary<Guid, RecipeVersion> versions = await db.RecipeVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
            List<RecipeVersionIngredient> recipe = await db.RecipeVersionIngredients.AsNoTracking().Where(i => versionIds.Contains(i.VersionId)).ToListAsync(ct);
            foreach (ProductionLine line in drafts)
            {
                RecipeVersion version = versions[line.RecipeVersionId];
                extras.Add((line.Id, recipe.Where(i => i.VersionId == version.Id).GroupBy(i => i.ItemId)
                    .ToDictionary(g => g.Key, g => version.Requirement(g.Sum(r => r.StockQty), line.PlannedServings))));
            }
        }

        Dictionary<Guid, LineSupplyState> states = await LineReadiness.AllocateAsync(db, stock, purchaseOrders, request.KitchenId, store.WarehouseId, extras, ct);
        HashSet<Guid> mine = [.. lines.Select(l => l.Id)];
        List<LineSupplyState> ordered = [.. states.Values.Where(s => mine.Contains(s.LineId))]; // AllocateAsync keeps the FIFO order
        List<Guid> itemIds = [.. ordered.SelectMany(s => s.Items).Select(i => i.ItemId).Distinct()];
        IReadOnlyList<KitchenWarehouseBalance> mains = await stock.GetWarehouseBalancesAsync(itemIds, ct);
        Dictionary<(Guid, Guid), decimal> waiting = await SupplyPlanner.WaitingToDispatchAsync(db, stock, [.. mains.Select(m => m.WarehouseId).Distinct()], ct);
        Dictionary<(Guid Warehouse, Guid Item), decimal> available = mains.GroupBy(m => (m.WarehouseId, m.ItemId))
            .ToDictionary(g => g.Key, g => Math.Max(0, g.Sum(m => m.Qty) - waiting.GetValueOrDefault(g.Key)));
        var warehouseNames = mains.GroupBy(m => m.WarehouseId).ToDictionary(g => g.Key, g => g.First().WarehouseNameAr);
        Dictionary<(Guid Warehouse, Guid Item), decimal> startAvailable = new(available);

        List<LineTransferPart> transfers = [];
        List<LinePurchasePart> purchases = [];
        foreach (LineSupplyState state in ordered)
        {
            foreach (LineItemSupply item in state.Items.Where(i => i.Need > 0))
            {
                decimal left = item.Need;
                foreach ((Guid warehouse, Guid _) in available.Where(a => a.Key.Item == item.ItemId && a.Value > 0)
                    .OrderByDescending(a => a.Value).ThenBy(a => warehouseNames.GetValueOrDefault(a.Key.Warehouse), StringComparer.Ordinal).Select(a => a.Key).ToList())
                {
                    if (left <= 0)
                    {
                        break;
                    }

                    decimal take = Math.Min(left, available[(warehouse, item.ItemId)]);
                    available[(warehouse, item.ItemId)] -= take;
                    left -= take;
                    transfers.Add(new LineTransferPart(state.LineId, warehouse, item.ItemId, take));
                }

                if (left > 0)
                {
                    purchases.Add(new LinePurchasePart(state.LineId, item.ItemId, left));
                }
            }
        }

        List<RequestItemPlan> items = [];
        foreach (Guid itemId in itemIds)
        {
            List<LineItemSupply> rows = [.. ordered.SelectMany(s => s.Items).Where(i => i.ItemId == itemId)];
            List<RequestMaterialWarehouse> warehouses = [.. startAvailable.Where(a => a.Key.Item == itemId)
                .Select(a => new RequestMaterialWarehouse(a.Key.Warehouse, warehouseNames.GetValueOrDefault(a.Key.Warehouse) ?? "", a.Value,
                    transfers.Where(t => t.ItemId == itemId && t.WarehouseId == a.Key.Warehouse).Sum(t => t.Qty)))
                .OrderByDescending(w => w.Available).ThenBy(w => w.WarehouseNameAr, StringComparer.Ordinal)];
            items.Add(new RequestItemPlan(
                itemId, rows.Sum(r => r.Required), rows.Sum(r => r.Consumed + r.Retained + r.Pending), rows.Sum(r => r.FromShared),
                warehouses.Sum(w => w.Available), transfers.Where(t => t.ItemId == itemId).Sum(t => t.Qty),
                purchases.Where(p => p.ItemId == itemId).Sum(p => p.Qty), warehouses));
        }

        return new RequestPlan(store.WarehouseId, drafts.Count > 0, items, transfers, purchases);
    }
#pragma warning restore AMS0002

    /// <summary>KD-1/KD-5: the price of each item - the request's override, else the V3 rate (&gt; 0), else the estimate.</summary>
    public static async Task<Dictionary<Guid, (decimal? Price, string Source)>> PricesAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IUnitCostEstimator estimator, Guid requestId, IReadOnlyCollection<Guid> itemIds, CancellationToken ct)
    {
        Dictionary<Guid, decimal> overrides = await db.ProductionRequestPriceOverrides.AsNoTracking()
            .Where(o => o.RequestId == requestId && itemIds.Contains(o.ItemId)).ToDictionaryAsync(o => o.ItemId, o => o.Price, ct);
        IReadOnlyDictionary<Guid, decimal> rates = await stock.GetRatesAsync(itemIds, ct);
        List<Guid> rest = [.. itemIds.Where(i => !overrides.ContainsKey(i) && rates.GetValueOrDefault(i) <= 0)];
        IReadOnlyDictionary<Guid, UnitCostEstimate> estimates = rest.Count == 0 ? new Dictionary<Guid, UnitCostEstimate>() : await estimator.EstimateAsync(rest, ct);
        Dictionary<Guid, (decimal?, string)> result = [];
        foreach (Guid id in itemIds)
        {
            result[id] = overrides.TryGetValue(id, out decimal o) ? (o, PriceSources.Override)
                : rates.GetValueOrDefault(id) is > 0 and var r ? (r, PriceSources.Stock)
                : estimates.GetValueOrDefault(id)?.UnitCost is > 0 and var e ? (e, PriceSources.Estimate)
                : (null, PriceSources.None);
        }

        return result;
    }
}

/// <summary>KD-1: the price source words (the web shows «معدّل» / «مخزون» / «تقديري» / «بلا سعر»).</summary>
internal static class PriceSources
{
    public const string Override = "Override";
    public const string Stock = "Stock";
    public const string Estimate = "Estimate";
    public const string None = "None";
}

/// <summary>KD-1: <c>GET /api/kitchen/production-requests/{id}/materials</c> - works on a Draft request too.</summary>
internal sealed class GetRequestMaterialsHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, IUnitCostEstimator estimator,
    ICurrentUser currentUser) : IQueryHandler<GetRequestMaterialsQuery, RequestMaterials>
{
    public async Task<Result<RequestMaterials>> HandleAsync(GetRequestMaterialsQuery query, CancellationToken ct = default)
    {
        ProductionRequest? request = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(r => r.Id == query.RequestId, ct);
        if (request is null)
        {
            return ProductionRequestErrors.NotFound;
        }

        Result<RequestPlan> plan = await RequestMaterialsPlanner.BuildAsync(db, stock, purchaseOrders, request, ct);
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        List<Guid> itemIds = [.. plan.Value!.Items.Select(i => i.ItemId)];
        Dictionary<Guid, (decimal? Price, string Source)> prices = await RequestMaterialsPlanner.PricesAsync(db, stock, estimator, request.Id, itemIds, ct);
        var names = (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        List<RequestMaterialItem> items = [.. plan.Value.Items
            .Select(i =>
            {
                (decimal? price, string source) = prices[i.ItemId];
                return new RequestMaterialItem(
                    i.ItemId, names.GetValueOrDefault(i.ItemId), Round(i.Needed), Round(i.Covered), Round(i.FromStore), Round(i.InWarehouses),
                    Round(i.FromWarehouses), Round(i.ToBuy), price, source, price is { } p ? Math.Round(i.Needed * p, 2) : null,
                    price is { } q ? Math.Round(i.ToBuy * q, 2) : null,
                    [.. i.Warehouses.Select(w => w with { Available = Round(w.Available), Take = Round(w.Take) })]);
            })
            .OrderBy(i => i.ItemNameAr, StringComparer.Ordinal)];
        var result = new RequestMaterials(
            request.Id, request.Number, plan.Value.StoreWarehouseId, plan.Value.HasDraftLines, items,
            items.Any(i => i.Value is not null) ? items.Sum(i => i.Value ?? 0) : null, items.Any(i => i.ToBuyValue is not null) ? items.Sum(i => i.ToBuyValue ?? 0) : null);
        return CostVisibility.Redact(result, CostVisibility.Visible(currentUser));
    }

    private static decimal Round(decimal v) => Math.Round(v, 3);
}
