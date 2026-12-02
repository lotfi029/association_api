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
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KV2-K6 (BRD SU-1, plan §C.3 "Supply plan"): the ONE supply split of a line - the store's free shared stock (after the lines
/// approved before it, <see cref="LineReadiness.AllocateAsync"/>), then the chosen main warehouse (minus what other kitchens'
/// transfer requests from it still wait to dispatch), then purchase. No zero lines; nothing duplicated against what is already
/// on its way (pending supplies are subtracted first).
/// </summary>
internal static class SupplyPlanner
{
    public static async Task<Result<LineSupplyPlan>> BuildAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ProductionLine line, Guid? sourceWarehouseId, CancellationToken ct)
    {
        if (!line.IsApproved)
        {
            return LineErrors.NotApproved;
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(line.KitchenId, ct);
        if (store is null)
        {
            return SupplyErrors.StoreMissing;
        }

        if (sourceWarehouseId == store.WarehouseId)
        {
            return SupplyErrors.SourceIsStore;
        }

        Dictionary<Guid, LineSupplyState> states = await LineReadiness.AllocateAsync(db, stock, purchaseOrders, line.KitchenId, store.WarehouseId, null, ct);
        if (!states.TryGetValue(line.Id, out LineSupplyState? state))
        {
            return LineErrors.NotOpen;
        }

        List<Guid> itemIds = [.. state.Items.Select(i => i.ItemId)];
        IReadOnlyList<KitchenWarehouseBalance> mains = await stock.GetWarehouseBalancesAsync(itemIds, ct);
        Dictionary<(Guid, Guid), decimal> waiting = await WaitingToDispatchAsync(db, stock, [.. mains.Select(m => m.WarehouseId).Distinct()], ct);
        IReadOnlyDictionary<Guid, decimal> rates = await stock.GetRatesAsync(itemIds, ct);
        var names = (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(i => i.ItemId, i => i.NameAr);

        List<SupplyPlanItem> items = [];
        foreach (LineItemSupply i in state.Items.OrderBy(i => names.GetValueOrDefault(i.ItemId), StringComparer.Ordinal))
        {
            List<SupplyWarehouse> warehouses = [.. mains.Where(m => m.ItemId == i.ItemId)
                .Select(m => new SupplyWarehouse(m.WarehouseId, m.WarehouseNameAr, Math.Max(0, m.Qty - waiting.GetValueOrDefault((m.WarehouseId, i.ItemId)))))
                .OrderByDescending(w => w.Available).ThenBy(w => w.WarehouseNameAr, StringComparer.Ordinal)];
            decimal available = sourceWarehouseId is { } src
                ? warehouses.FirstOrDefault(w => w.WarehouseId == src)?.Available ?? 0
                : warehouses.FirstOrDefault()?.Available ?? 0;
            decimal fromMain = Math.Min(i.Need, available);
            items.Add(new SupplyPlanItem(
                i.ItemId, names.GetValueOrDefault(i.ItemId), i.Required, i.Consumed, i.Retained, i.Pending, i.FromShared, fromMain, i.Need - fromMain,
                rates.GetValueOrDefault(i.ItemId), warehouses));
        }

        return new LineSupplyPlan(line.Id, line.Number, sourceWarehouseId, items);
    }

#pragma warning disable AMS0002 // the availability of an Inventory warehouse: every kitchen's undispatched requests from it (quantities only)
    /// <summary>Per (warehouse, item): what kitchens' submitted transfer requests from those warehouses still wait to dispatch
    /// (the ST is still a Draft) - SU-1's "minus Draft transfer requests".</summary>
    internal static async Task<Dictionary<(Guid, Guid), decimal>> WaitingToDispatchAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IReadOnlyCollection<Guid> warehouseIds, CancellationToken ct)
    {
        if (warehouseIds.Count == 0)
        {
            return [];
        }

        var rows = await (
                from r in db.MaterialRequests
                join l in db.MaterialRequestLines on r.Id equals l.RequestId
                where warehouseIds.Contains(r.SourceWarehouseId) && r.TransferDocumentId != null && r.Status == MaterialRequestStatus.Submitted && l.RequestedQty > 0
                select new { r.SourceWarehouseId, TransferId = r.TransferDocumentId!.Value, l.ItemId, l.RequestedQty })
            .AsNoTracking().ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        HashSet<Guid> drafts = [.. (await stock.GetDocumentsAsync([.. rows.Select(r => r.TransferId).Distinct()], ct))
            .Where(d => d.Status == "Draft").Select(d => d.DocumentId)];
        return rows.Where(r => drafts.Contains(r.TransferId)).GroupBy(r => (r.SourceWarehouseId, r.ItemId)).ToDictionary(g => g.Key, g => g.Sum(r => r.RequestedQty));
    }
#pragma warning restore AMS0002
}

/// <summary>KV2-K6: material request rows with their transfer and PO status (a fixed number of queries).</summary>
internal static class MaterialRequestReads
{
    public static async Task<IReadOnlyList<MaterialRequestSummary>> SummariesAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, IQueryable<MaterialRequest> requests, CancellationToken ct)
    {
        List<MaterialRequest> rows = await requests.AsNoTracking().OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Id).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        List<Guid> ids = [.. rows.Select(r => r.Id)];
        List<MaterialRequestLine> lines = await db.MaterialRequestLines.AsNoTracking().Where(l => ids.Contains(l.RequestId)).ToListAsync(ct);
        List<Guid> lineIds = [.. rows.Where(r => r.LineId != null).Select(r => r.LineId!.Value).Distinct()];
        Dictionary<Guid, string> lineNumbers = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Number, ct);
        var transfers = (await stock.GetDocumentsAsync([.. rows.Where(r => r.TransferDocumentId != null).Select(r => r.TransferDocumentId!.Value).Distinct()], ct))
            .ToDictionary(d => d.DocumentId, d => d.Status);
        var pos = (await purchaseOrders.GetAsync([.. rows.Where(r => r.PurchaseOrderId != null).Select(r => r.PurchaseOrderId!.Value).Distinct()], ct))
            .ToDictionary(p => p.Id);
        var names = (await stock.GetItemsAsync([.. lines.Select(l => l.ItemId).Distinct()], ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        return [.. rows.Select(r =>
        {
            PurchaseOrderRef? po = r.PurchaseOrderId is { } p ? pos.GetValueOrDefault(p) : null;
            return new MaterialRequestSummary(
                r.Id, r.Number, r.KitchenId, r.SeasonId, r.LineId, r.LineId is { } l ? lineNumbers.GetValueOrDefault(l) : null, r.SourceWarehouseId, r.NeededBy,
                r.Status.ToString(), r.TransferDocumentId, r.TransferDocumentNumber, r.TransferDocumentId is { } t ? transfers.GetValueOrDefault(t) : null,
                r.PurchaseOrderId, po?.Number, po?.Status ?? (r.PurchaseOrderId is null ? null : "Pending"), r.RequestedDeliveryDate, r.RejectReason,
                r.SubmittedAtUtc,
                [.. lines.Where(x => x.RequestId == r.Id).OrderBy(x => names.GetValueOrDefault(x.ItemId), StringComparer.Ordinal)
                    .Select(x => new MaterialRequestLineItem(x.ItemId, names.GetValueOrDefault(x.ItemId), x.RequestedQty, x.ReceivedQty, x.PurchaseQty, x.PurchaseReceivedQty))]);
        })];
    }
}

internal sealed class GetSupplyPlanHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser)
    : IQueryHandler<GetSupplyPlanQuery, LineSupplyPlan>
{
    public async Task<Result<LineSupplyPlan>> HandleAsync(GetSupplyPlanQuery query, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(l => l.Id == query.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result<LineSupplyPlan> plan = await SupplyPlanner.BuildAsync(db, stock, purchaseOrders, line, query.SourceWarehouseId, ct);
        bool cost = CostVisibility.Visible(currentUser);
        return plan.IsFailure ? plan : plan.Value! with { Items = [.. plan.Value!.Items.Select(i => CostVisibility.Redact(i, cost))] };
    }
}

internal sealed class GetMaterialRequestsHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders)
    : IQueryHandler<GetMaterialRequestsQuery, IReadOnlyList<MaterialRequestSummary>>
{
    public async Task<Result<IReadOnlyList<MaterialRequestSummary>>> HandleAsync(GetMaterialRequestsQuery query, CancellationToken ct = default)
    {
        IQueryable<MaterialRequest> rows = db.MaterialRequests.ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } k)
        {
            rows = rows.Where(r => r.KitchenId == k);
        }

        if (query.SeasonId is { } s)
        {
            rows = rows.Where(r => r.SeasonId == s);
        }

        if (query.LineId is { } l)
        {
            rows = rows.Where(r => r.LineId == l);
        }

        if (BuildingBlocks.EnumInput.TryParseDefined(query.Status, out MaterialRequestStatus status))
        {
            rows = rows.Where(r => r.Status == status);
        }

        return Result.Success(await MaterialRequestReads.SummariesAsync(db, kitchenContext, stock, purchaseOrders, rows.Take(500), ct));
    }
}

internal sealed class GetMaterialRequestHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders)
    : IQueryHandler<GetMaterialRequestQuery, MaterialRequestSummary>
{
    public async Task<Result<MaterialRequestSummary>> HandleAsync(GetMaterialRequestQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<MaterialRequestSummary> rows = await MaterialRequestReads.SummariesAsync(db, kitchenContext, stock, purchaseOrders, db.MaterialRequests.ApplyKitchenScope(kitchenContext).Where(r => r.Id == query.Id), ct);
        return rows.Count == 0 ? RequestErrors.NotFound : rows[0];
    }
}

/// <summary>Plan §C.6 "/store": per item - store balance, attributed to lines, shared, in transit to the store.</summary>
internal sealed class GetKitchenStoreHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetKitchenStoreQuery, KitchenStoreView>
{
    public async Task<Result<KitchenStoreView>> HandleAsync(GetKitchenStoreQuery query, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, query.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(query.KitchenId, ct);
        if (store is null)
        {
            return new KitchenStoreView(query.KitchenId, null, null, []);
        }

        IReadOnlyList<KitchenStoreBalance> balances = await stock.GetStoreBalancesAsync(store.WarehouseId, null, ct);
        Dictionary<Guid, decimal> attributed = await LineMaterials.AttributedAsync(db, query.KitchenId, ct);
        List<Guid> transfers = await db.MaterialRequests.ApplyKitchenScope(kitchenContext)
            .Where(r => r.KitchenId == query.KitchenId && r.TransferDocumentId != null
                && (r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled))
            .Select(r => r.TransferDocumentId!.Value).Distinct().ToListAsync(ct);
        var inTransit = (await stock.GetDocumentsAsync(transfers, ct)).Where(d => d.Status == "InTransit")
            .SelectMany(d => d.Lines).GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(l => l.SentQty ?? l.Qty));
        List<Guid> itemIds = [.. balances.Select(b => b.ItemId).Union(inTransit.Keys).Union(attributed.Keys).Distinct()];
        var names = (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        var byItem = balances.ToDictionary(b => b.ItemId);
        List<KitchenStoreItem> items = [.. itemIds.Select(id =>
        {
            KitchenStoreBalance? b = byItem.GetValueOrDefault(id);
            decimal qty = b?.Qty ?? 0;
            decimal attr = attributed.GetValueOrDefault(id);
            return new KitchenStoreItem(id, names.GetValueOrDefault(id), qty, b?.Rate ?? 0, b?.Value ?? 0, attr, Math.Max(0, qty - attr), inTransit.GetValueOrDefault(id));
        }).Where(i => i.Qty != 0 || i.InTransit != 0 || i.Attributed != 0).OrderBy(i => i.ItemNameAr, StringComparer.Ordinal)];
        bool cost = CostVisibility.Visible(currentUser);
        return new KitchenStoreView(query.KitchenId, store.WarehouseId, store.NameAr, [.. items.Select(i => CostVisibility.Redact(i, cost))]);
    }
}

/// <summary>K-R3 (store A): one item's line movements in the kitchen store - the rows behind its attributed figure.</summary>
internal sealed class GetKitchenStoreItemHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetKitchenStoreItemQuery, KitchenStoreItemMovements>
{
    public async Task<Result<KitchenStoreItemMovements>> HandleAsync(GetKitchenStoreItemQuery query, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, query.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        var rows = await db.LineMaterialMovements.AsNoTracking()
            .Where(m => m.KitchenId == query.KitchenId && m.ItemId == query.ItemId)
            .OrderByDescending(m => m.AtUtc).ThenByDescending(m => m.Id).Take(200)
            .Select(m => new { m.AtUtc, m.LineId, m.Kind, m.Qty, m.Value, m.InvDocumentNumber })
            .ToListAsync(ct);
        List<Guid> lineIds = [.. rows.Select(r => r.LineId).Distinct()];
        Dictionary<Guid, string> numbers = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Number, ct);
        string? name = (await stock.GetItemsAsync([query.ItemId], ct)).FirstOrDefault()?.NameAr;
        bool cost = CostVisibility.Visible(currentUser);
        return new KitchenStoreItemMovements(query.KitchenId, query.ItemId, name, [.. rows.Select(r => new KitchenStoreItemMovement(
            r.AtUtc, r.LineId, numbers.GetValueOrDefault(r.LineId), r.Kind.ToString(), r.Qty, cost ? r.Value : null, r.InvDocumentNumber))]);
    }
}

/// <summary>The kitchen's transfers (from its material requests), with what was sent and received and the transit loss (V5).</summary>
internal sealed class GetKitchenTransfersHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetKitchenTransfersQuery, IReadOnlyList<KitchenTransferItem>>
{
    public async Task<Result<IReadOnlyList<KitchenTransferItem>>> HandleAsync(GetKitchenTransfersQuery query, CancellationToken ct = default)
    {
        IQueryable<MaterialRequest> rows = db.MaterialRequests.ApplyKitchenScope(kitchenContext).Where(r => r.TransferDocumentId != null);
        if (query.KitchenId is { } k)
        {
            rows = rows.Where(r => r.KitchenId == k);
        }

        if (query.LineId is { } l)
        {
            rows = rows.Where(r => r.LineId == l);
        }

        var requests = await rows.AsNoTracking().OrderByDescending(r => r.CreatedAtUtc).Take(500)
            .Select(r => new { r.Id, r.Number, r.LineId, TransferId = r.TransferDocumentId!.Value }).ToListAsync(ct);
        List<Guid> lineIds = [.. requests.Where(r => r.LineId != null).Select(r => r.LineId!.Value).Distinct()];
        Dictionary<Guid, string> lineNumbers = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(x => lineIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Number, ct);
        var docs = (await stock.GetDocumentsAsync([.. requests.Select(r => r.TransferId).Distinct()], ct)).ToDictionary(d => d.DocumentId);
        Dictionary<Guid, HashSet<Guid>> own = await TransferLines.OwnLinesAsync(db, [.. requests.Select(r => r.Id)], ct);
        bool cost = CostVisibility.Visible(currentUser);
        return requests.Where(r => docs.ContainsKey(r.TransferId)).Select(r =>
        {
            KitchenDocInfo d = docs[r.TransferId];
            return new KitchenTransferItem(
                d.DocumentId, d.Number, d.Status, d.SourceWarehouseId, r.Id, r.Number, r.LineId, r.LineId is { } x ? lineNumbers.GetValueOrDefault(x) : null,
                d.SubmittedAtUtc, d.ReceivedAtUtc, d.ShortfallReason,
                [.. TransferLines.Of(d, own.GetValueOrDefault(r.Id)).Select(TransferLines.Item).Select(i => CostVisibility.Redact(i, cost))]);
        }).ToList();
    }
}

internal static class TransferLines
{
    /// <summary>A transfer line as the kitchen sees it: sent (dispatch), received, and the transit loss at the dispatch rate (V5).</summary>
    public static ReceivedTransferItem Item(KitchenPostedLine l)
    {
        decimal sent = l.SentQty ?? l.Qty;
        decimal loss = Math.Max(0, sent - l.Qty);
        return new ReceivedTransferItem(l.DocumentLineId, l.ItemId, sent, l.Qty, l.Rate, loss, decimal.Round(loss * l.Rate, 2));
    }

    /// <summary>KD-2: the transfer lines each material request owns (a production request's approval sends one transfer per
    /// warehouse for all its lines). A request with no linked line (older rows) owns the whole document.</summary>
    public static async Task<Dictionary<Guid, HashSet<Guid>>> OwnLinesAsync(KitchenDbContext db, IReadOnlyCollection<Guid> requestIds, CancellationToken ct) =>
        (await db.MaterialRequestLines.AsNoTracking().Where(l => requestIds.Contains(l.RequestId) && l.TransferLineId != null)
            .Select(l => new { l.RequestId, LineId = l.TransferLineId!.Value }).ToListAsync(ct))
        .GroupBy(x => x.RequestId).ToDictionary(g => g.Key, g => g.Select(x => x.LineId).ToHashSet());

    /// <summary>The document's lines a request owns (all of them when <paramref name="own"/> is null).</summary>
    public static IEnumerable<KitchenPostedLine> Of(KitchenDocInfo doc, HashSet<Guid>? own) =>
        own is null ? doc.Lines : doc.Lines.Where(l => own.Contains(l.DocumentLineId));
}
