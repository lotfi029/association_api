using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Production;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Domain.Returns;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Lines;

/// <summary>
/// KV2-K7 (BRD §9.1, §12.3, R6, V5): the production line card - one builder for the live card and the frozen snapshot. Net issued =
/// received + from shared − returned; cost uses consumption only (a return never changes the cost per serving, R6); the transit
/// loss of the line's transfers = shortfall × dispatch rate.
/// </summary>
internal static class LineCardBuilder
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<ProductionLineCard?> BuildAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, Guid lineId, CancellationToken ct)
    {
        List<ProductionLineSummary> rows = await ProductionReads.LinesAsync(db, db.ProductionLines.ApplyKitchenScope(kitchenContext).Where(l => l.Id == lineId), ct);
        if (rows.Count == 0)
        {
            return null;
        }

        ProductionLineSummary line = rows[0];
        ProductionLine entity = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstAsync(l => l.Id == lineId, ct);
        List<ProductionLineIngredient> ingredients = await LineMaterials.IngredientsAsync(db, [lineId], ct);
        var balances = (await LineMaterials.BalancesAsync(db, [lineId], ct)).ToDictionary(b => b.ItemId);
        var values = await db.LineMaterialMovements.AsNoTracking().Where(m => m.LineId == lineId)
            .GroupBy(m => new { m.ItemId, m.Kind }).Select(g => new { g.Key.ItemId, g.Key.Kind, Value = g.Sum(m => m.Value) }).ToListAsync(ct);
        decimal V(Guid item, LineMaterialKind kind) => values.Where(v => v.ItemId == item && v.Kind == kind).Sum(v => v.Value);
        List<Guid> items = [.. ingredients.Select(i => i.ItemId).Union(balances.Keys).Distinct()];
        var refs = (await stock.GetItemsAsync(items, ct)).ToDictionary(i => i.ItemId);
        int produced = entity.ProducedServings;

        List<LineCardMaterial> materials = [.. items.Select(item =>
        {
            List<ProductionLineIngredient> rowsOf = [.. ingredients.Where(i => i.ItemId == item)];
            LineItemBalance b = balances.GetValueOrDefault(item) ?? new LineItemBalance(lineId, item, 0, 0, 0, 0, 0, 0, 0);
            decimal planned = rowsOf.Sum(i => i.PlannedTotal);
            return new LineCardMaterial(
                item, refs.GetValueOrDefault(item)?.NameAr, entity.PlannedServings == 0 ? 0 : decimal.Round(planned / entity.PlannedServings, 6), planned,
                b.Received - b.ReceiptCancelled, b.FromShared, b.Returned, b.Received - b.ReceiptCancelled + b.FromShared - b.Returned, b.Consumed, b.Wasted, b.Released,
                b.Retained, produced == 0 ? 0 : decimal.Round(b.Consumed / produced, 6), V(item, LineMaterialKind.Consumed), V(item, LineMaterialKind.Wasted),
                rowsOf.Count > 0 && rowsOf.All(i => i.IsExtra), refs.GetValueOrDefault(item)?.StockUomNameAr, MaterialStatus(planned, b));
        }).OrderBy(m => m.IsExtra).ThenBy(m => m.ItemNameAr, StringComparer.Ordinal)];
        List<LineCardMaterial> oneServing = [.. materials.Where(m => m.Consumed > 0).Select(m => m with
        {
            PlannedTotal = m.PlannedPerServing,
            Consumed = m.ActualPerServing,
            ConsumedValue = produced == 0 ? 0 : decimal.Round((m.ConsumedValue ?? 0) / produced, 4),
            WastedValue = produced == 0 ? 0 : decimal.Round((m.WastedValue ?? 0) / produced, 4),
        })];

        var runs = await db.ProductionRuns.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(r => r.LineId == lineId).OrderBy(r => r.EndAtUtc)
            .Select(r => new { r.Id, r.Number, r.RunDate, r.StartAtUtc, r.EndAtUtc, r.Servings, r.Cost, r.WasteCost, r.EmployeeId }).ToListAsync(ct);
        HashSet<Guid> overhead = [.. ingredients.GroupBy(i => i.ItemId).Where(g => g.All(i => i.IsExtra && i.ChargeToOverhead)).Select(g => g.Key)];
        HashSet<Guid> extras = [.. ingredients.GroupBy(i => i.ItemId).Where(g => g.All(i => i.IsExtra)).Select(g => g.Key)];
        decimal actual = runs.Sum(r => r.Cost);
        decimal waste = materials.Sum(m => m.WastedValue ?? 0);

        // Supply: the line's transfers (sent / received / transit loss at the dispatch rate), purchases and returns.
        List<MaterialRequest> requests = await db.MaterialRequests.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(r => r.LineId == lineId).ToListAsync(ct);
        IReadOnlyList<KitchenDocInfo> transfers = await stock.GetDocumentsAsync([.. requests.Where(r => r.TransferDocumentId != null).Select(r => r.TransferDocumentId!.Value).Distinct()], ct);
        // KD-2: a shared transfer shows only this line's own lines.
        Dictionary<Guid, HashSet<Guid>> ownLines = await TransferLines.OwnLinesAsync(db, [.. requests.Select(r => r.Id)], ct);
        List<LineCardSupply> supply = [.. transfers.Select(d =>
        {
            HashSet<Guid>? own = requests.Where(r => r.TransferDocumentId == d.DocumentId).Select(r => ownLines.GetValueOrDefault(r.Id))
                .Aggregate((HashSet<Guid>?)null, (acc, s) => s is null ? acc : [.. (acc ?? []).Union(s)]);
            List<ReceivedTransferItem> lines = [.. TransferLines.Of(d, own).Select(TransferLines.Item)];
            return new LineCardSupply("Transfer", d.Number, d.Status, lines.Sum(l => l.SentQty), lines.Sum(l => l.ReceivedQty), lines.Sum(l => l.TransitLossQty), lines.Sum(l => l.TransitLossValue));
        })];
        IReadOnlyList<PurchaseOrderRef> pos = await purchaseOrders.GetAsync([.. requests.Where(r => r.PurchaseOrderId != null).Select(r => r.PurchaseOrderId!.Value)], ct);
        List<MaterialRequestLine> requestLines = await db.MaterialRequestLines.AsNoTracking().Where(l => requests.Select(r => r.Id).Contains(l.RequestId)).ToListAsync(ct);
        supply.AddRange(requests.Where(r => r.PurchaseOrderId != null).Select(r => new LineCardSupply(
            "Purchase", pos.FirstOrDefault(p => p.Id == r.PurchaseOrderId)?.Number ?? "—", pos.FirstOrDefault(p => p.Id == r.PurchaseOrderId)?.Status,
            requestLines.Where(l => l.RequestId == r.Id).Sum(l => l.PurchaseQty), requestLines.Where(l => l.RequestId == r.Id).Sum(l => l.PurchaseReceivedQty), 0, 0,
            requestLines.Where(l => l.RequestId == r.Id).Sum(l => l.PurchaseNotOrderedQty),
            requestLines.Where(l => l.RequestId == r.Id && l.PurchaseNotOrderedReason != null).Select(l => l.PurchaseNotOrderedReason).FirstOrDefault())));
        supply.AddRange(await db.KitchenReturns.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(r => r.LineId == lineId)
            .Join(db.KitchenReturnLines, r => r.Id, l => l.ReturnId, (r, l) => new { r.Number, r.Status, l.Qty })
            .GroupBy(x => new { x.Number, x.Status })
            .Select(g => new LineCardSupply("Return", g.Key.Number, g.Key.Status.ToString(), g.Sum(x => x.Qty), g.Sum(x => x.Qty), 0, 0))
            .ToListAsync(ct));

        List<LineCardBatch> batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(b => b.ProductionLineId == lineId).OrderBy(b => b.ProducedAtUtc)
            .Select(b => new LineCardBatch(b.Id, b.Number, b.ProducedQty, b.RemainingQty, b.UseByUtc, b.InWarehouseQty)).ToListAsync(ct);
        List<LineStatusItem> timeline = await db.ProductionLineStatusHistory.AsNoTracking().Where(h => h.LineId == lineId).OrderBy(h => h.AtUtc).ThenBy(h => h.Id)
            .Select(h => new LineStatusItem(h.FromStatus.ToString(), h.ToStatus.ToString(), h.Note, h.EmployeeId, h.AtUtc)).ToListAsync(ct);
        decimal? perServing = produced == 0 ? null : decimal.Round(actual / produced, 4);
        return new ProductionLineCard(
            line, entity.PlannedServings, produced, entity.OpenServings, Math.Max(0, produced - entity.PlannedServings),
            entity.RunCount, entity.FirstRunAtUtc, entity.LastRunAtUtc, decimal.Round(runs.Sum(r => (decimal)(r.EndAtUtc - r.StartAtUtc).TotalHours), 2), materials,
            oneServing,
            new LineCardCost(
                entity.EstCost, entity.EstPerServing, actual, perServing, decimal.Round(waste, 2),
                decimal.Round(materials.Where(m => extras.Contains(m.ItemId) && !overhead.Contains(m.ItemId)).Sum(m => m.ConsumedValue ?? 0), 2),
                decimal.Round(materials.Where(m => overhead.Contains(m.ItemId)).Sum(m => m.ConsumedValue ?? 0), 2), supply.Sum(s => s.TransitLossValue ?? 0),
                perServing is { } p && entity.EstPerServing is { } e ? p - e : null),
            supply,
            [.. runs.Select(r => new LineCardRun(r.Id, r.Number, r.RunDate, r.StartAtUtc, r.EndAtUtc, r.Servings, r.Cost, r.WasteCost, r.EmployeeId))],
            batches, timeline, false, null);
    }

    /// <summary>Plan A2: «استُهلك» once the planned quantity is used, «كافٍ» while what the line holds and used covers it, else «ناقص».</summary>
    public static string MaterialStatus(decimal planned, LineItemBalance b) =>
        planned > 0 && b.Consumed >= planned ? "Consumed"
        : b.Retained + b.Consumed >= planned ? "Enough"
        : "Short";

    public static string Serialize(ProductionLineCard card) => JsonSerializer.Serialize(card, Json);

    public static ProductionLineCard? Deserialize(string json) => JsonSerializer.Deserialize<ProductionLineCard>(json, Json);
}

/// <summary>§9.1: the card - the frozen snapshot of a closed line, else built live.</summary>
internal sealed class GetProductionLineCardHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, IUnitCostEstimator estimator,
    ICurrentUser currentUser)
    : IQueryHandler<GetProductionLineCardQuery, ProductionLineCard>
{
    public async Task<Result<ProductionLineCard>> HandleAsync(GetProductionLineCardQuery query, CancellationToken ct = default)
    {
        if (!await db.ProductionLines.ApplyKitchenScope(kitchenContext).AnyAsync(l => l.Id == query.LineId, ct))
        {
            return LineErrors.NotFound;
        }

        LineSnapshot? snapshot = await db.LineSnapshots.AsNoTracking().FirstOrDefaultAsync(s => s.LineId == query.LineId, ct);
        if (snapshot is not null && LineCardBuilder.Deserialize(snapshot.Json) is { } frozen)
        {
            ProductionLineCard f = await WithOtherCostsAsync(frozen with { Frozen = true, FrozenAtUtc = snapshot.FrozenAtUtc }, ct);
            return CostVisibility.Redact(f, CostVisibility.Visible(currentUser));
        }

        ProductionLineCard? card = await LineCardBuilder.BuildAsync(db, kitchenContext, stock, purchaseOrders, query.LineId, ct);
        return card is null ? LineErrors.NotFound : CostVisibility.Redact(await WithOtherCostsAsync(card, ct), CostVisibility.Visible(currentUser));
    }

    /// <summary>KPW + plan A2: the line's «تكاليف أخرى» are read live, also over a frozen card (labour is often known after production).
    /// Three figures, each split Recipe / Extras / Other: estimated = the approval-day estimate + the extras at their value when added +
    /// other; current = the planned quantities at today's prices (the line warehouse's rate → E4 → none) + other; actual = consumption + other
    /// (null before production). The cost of one meal = total ÷ produced, else (estimate + other) ÷ planned, marked estimated.</summary>
    private async Task<ProductionLineCard> WithOtherCostsAsync(ProductionLineCard card, CancellationToken ct)
    {
        Guid lineId = card.Line.Id;
        decimal other = (await Production.LineOtherCosts.ReadAsync(db, [lineId], ct)).GetValueOrDefault(lineId);
        decimal materials = card.Cost.ActualCost ?? 0;
        (decimal? per, bool estimated) = Production.LineOtherCosts.PerServing(materials, other, card.ProducedServings, card.Cost.EstCost, card.PlannedServings);

        // Current: the planned quantities (recipe rows and extra rows apart) at today's prices.
        List<ProductionLineIngredient> ingredients = await LineMaterials.IngredientsAsync(db, [lineId], ct);
        List<Guid> itemIds = [.. ingredients.Select(i => i.ItemId).Distinct()];
        Dictionary<Guid, (decimal? Price, string Source)> prices = itemIds.Count == 0 ? []
            : await LineMaterialsPlanner.PricesAsync(stock, estimator, card.Line.WarehouseId ?? Guid.Empty, itemIds, ct);
        decimal? CurrentOf(bool extra)
        {
            List<ProductionLineIngredient> rows = [.. ingredients.Where(i => i.IsExtra == extra)];
            if (rows.Count == 0)
            {
                return extra ? null : 0;
            }

            return rows.All(i => prices.GetValueOrDefault(i.ItemId).Price is null)
                ? null
                : decimal.Round(rows.Sum(i => i.PlannedTotal * (prices.GetValueOrDefault(i.ItemId).Price ?? 0)), 2);
        }

        decimal? recipeCurrent = CurrentOf(false);
        decimal? extrasCurrent = CurrentOf(true);
        decimal? extrasEstimated = await db.ProductionExtras.AsNoTracking()
            .Where(e => e.ProductionLineId == lineId && e.Status == ExtraStatus.Approved && e.EstimatedValue != null)
            .SumAsync(e => (decimal?)e.EstimatedValue, ct);
        bool produced = card.ProducedServings > 0;
        decimal extrasActual = (card.Cost.ExtrasCost ?? 0) + (card.Cost.OverheadExtras ?? 0);
        List<LineCardCostPart> parts =
        [
            new("Recipe", card.Cost.EstCost, recipeCurrent, produced ? decimal.Round(materials - extrasActual, 2) : null),
            new("Extras", extrasEstimated is { } xe ? decimal.Round(xe, 2) : null, extrasCurrent, produced ? decimal.Round(extrasActual, 2) : null),
            new("Other", other, other, produced ? other : null),
        ];

        // Owner (2026-12-03): the estimate, the actual and «الفرق» all include the line's other costs, so they compare like for like.
        decimal? estMaterials = card.Cost.EstCost is null && extrasEstimated is null ? null : (card.Cost.EstCost ?? 0) + (extrasEstimated ?? 0);
        decimal? estTotal = estMaterials is { } est ? decimal.Round(est + other, 2) : other > 0 ? other : null;
        decimal? estPer = estTotal is { } et && card.PlannedServings > 0 ? decimal.Round(et / card.PlannedServings, 4) : null;
        decimal? actualPer = produced ? decimal.Round((materials + other) / card.ProducedServings, 4) : null;
        decimal? current = recipeCurrent is null && extrasCurrent is null ? null : decimal.Round((recipeCurrent ?? 0) + (extrasCurrent ?? 0) + other, 2);
        return card with
        {
            Cost = card.Cost with
            {
                OtherCost = other,
                TotalCost = decimal.Round(materials + other, 2),
                TotalPerServing = per,
                PerServingEstimated = estimated,
                EstTotalCost = estTotal,
                EstTotalPerServing = estPer,
                ActualTotalPerServing = actualPer,
                Variance = actualPer is { } ap && estPer is { } ep ? ap - ep : null,
                CurrentCost = current,
                CurrentPerServing = current is { } c && card.PlannedServings > 0 ? decimal.Round(c / card.PlannedServings, 4) : null,
                Parts = parts,
            },
        };
    }
}
