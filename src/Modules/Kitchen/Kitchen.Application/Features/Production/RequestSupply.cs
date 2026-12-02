using BuildingBlocks;
using BuildingBlocks.Outbox;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts.Events;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KD-2 (owner, 2026-12-01: "approval creates the transfer for what exists and a draft purchase order for what is missing"):
/// turns the request's ONE plan (<see cref="RequestMaterialsPlanner"/>) into supply, right after approval.
/// <list type="bullet">
/// <item>One material request (<c>KMR_</c>, Submitted) per (line, source warehouse) holding that line's transfer rows; a line's
/// purchase part goes on its first request (or a purchase-only request whose source is the kitchen store).</item>
/// <item>ONE transfer Draft per source warehouse (largest available first - the planner's order) shared by its requests; each
/// posted line is linked back to its row by position.</item>
/// <item>ONE purchase order per production request: <c>KitchenPurchaseRequested</c> with the request's id and number, one line
/// per item (summed), priced through <see cref="RequestMaterialsPlanner.PricesAsync"/>; Inventory creates the Draft PO
/// (source <c>KitchenRequest</c>), delivered straight to the kitchen store.</item>
/// </list>
/// Nothing is created when the plan needs nothing. Runs only under a caller holding the readiness lock.
/// </summary>
internal static class RequestSupply
{
#pragma warning disable AMS0002 // stages supply for a request the caller already loaded through its kitchen gate
    public static async Task<Result> CreateAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, IUnitCostEstimator estimator,
        ProductionRequest request, IReadOnlyList<ProductionLine> lines, TimeProvider time, CancellationToken ct)
    {
        Result<RequestPlan> built = await RequestMaterialsPlanner.BuildAsync(db, stock, purchaseOrders, request, ct);
        if (built.IsFailure)
        {
            return built.Error;
        }

        RequestPlan plan = built.Value!;
        if (plan.Transfers.Count == 0 && plan.Purchases.Count == 0)
        {
            return Result.Success();
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(time);
        var byId = lines.ToDictionary(l => l.Id);
        List<Guid> warehouseOrder = [.. plan.Transfers.Select(t => t.WarehouseId).Distinct()];

        // (line, warehouse) → its request; a line's purchase goes on its first one.
        Dictionary<(Guid Line, Guid Warehouse), MaterialRequest> requests = [];
        Dictionary<Guid, Dictionary<Guid, MaterialRequestLine>> rows = [];
        Dictionary<Guid, MaterialRequest> firstOfLine = [];
        Dictionary<Guid, List<(MaterialRequestLine Row, decimal Qty, Guid ItemId)>> transferRows = [];

        async Task<Result<MaterialRequest>> RequestFor(ProductionLine line, Guid warehouse)
        {
            if (requests.TryGetValue((line.Id, warehouse), out MaterialRequest? existing))
            {
                return existing;
            }

            string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
            Result<MaterialRequest> created = MaterialRequest.Create(
                number, line.KitchenId, line.SeasonId, line.Id, null, warehouse, line.PlannedDate, $"توريد طلب الإنتاج {request.Number}");
            if (created.IsFailure)
            {
                return created;
            }

            db.MaterialRequests.Add(created.Value!);
            requests[(line.Id, warehouse)] = created.Value!;
            rows[created.Value!.Id] = [];
            firstOfLine.TryAdd(line.Id, created.Value!);
            return created;
        }

        foreach (Guid warehouse in warehouseOrder)
        {
            foreach (LineTransferPart part in plan.Transfers.Where(t => t.WarehouseId == warehouse))
            {
                if (!byId.TryGetValue(part.LineId, out ProductionLine? line))
                {
                    continue;
                }

                Result<MaterialRequest> kmr = await RequestFor(line, warehouse);
                if (kmr.IsFailure)
                {
                    return kmr.Error;
                }

                Result<MaterialRequestLine> row = MaterialRequestLine.Create(kmr.Value!.Id, part.ItemId, part.Qty, 0);
                if (row.IsFailure)
                {
                    return row.Error;
                }

                db.MaterialRequestLines.Add(row.Value!);
                rows[kmr.Value!.Id][part.ItemId] = row.Value!;
                if (!transferRows.TryGetValue(warehouse, out List<(MaterialRequestLine Row, decimal Qty, Guid ItemId)>? list))
                {
                    transferRows[warehouse] = list = [];
                }

                list.Add((row.Value!, part.Qty, part.ItemId));
            }
        }

        List<LinePurchasePart> buys = [.. plan.Purchases.Where(p => byId.ContainsKey(p.LineId))];
        HashSet<MaterialRequest> buyers = [];
        foreach (LinePurchasePart part in buys)
        {
            ProductionLine line = byId[part.LineId];
            MaterialRequest? kmr = firstOfLine.GetValueOrDefault(line.Id);
            if (kmr is null)
            {
                Result<MaterialRequest> created = await RequestFor(line, plan.StoreWarehouseId);
                if (created.IsFailure)
                {
                    return created.Error;
                }

                kmr = created.Value!;
            }

            if (rows[kmr.Id].TryGetValue(part.ItemId, out MaterialRequestLine? existing))
            {
                existing.AddPurchase(part.Qty);
            }
            else
            {
                Result<MaterialRequestLine> row = MaterialRequestLine.Create(kmr.Id, part.ItemId, 0, part.Qty);
                if (row.IsFailure)
                {
                    return row.Error;
                }

                db.MaterialRequestLines.Add(row.Value!);
                rows[kmr.Id][part.ItemId] = row.Value!;
            }

            buyers.Add(kmr);
        }

        // One transfer per warehouse, its lines in the order above; posted lines keep that order (LineNo).
        Dictionary<MaterialRequest, (Guid Id, string Number)> transferOf = [];
        foreach (Guid warehouse in warehouseOrder.Where(transferRows.ContainsKey))
        {
            List<(MaterialRequestLine Row, decimal Qty, Guid ItemId)> list = transferRows[warehouse];
            MaterialRequest first = requests.First(r => r.Key.Warehouse == warehouse).Value;
            Result<KitchenPostedDoc> doc = await stock.CreateTransferRequestAsync(
                db, warehouse, plan.StoreWarehouseId, [.. list.Select(r => new KitchenStockLine(r.ItemId, r.Qty))],
                new KitchenDocRef(request.KitchenId, request.SeasonId, request.Id, null, MaterialRequester.TransferRefType, first.Id, request.Number), ct);
            if (doc.IsFailure)
            {
                return doc.Error;
            }

            for (int i = 0; i < list.Count && i < doc.Value!.Lines.Count; i++)
            {
                list[i].Row.LinkTransferLine(doc.Value.Lines[i].DocumentLineId);
            }

            foreach (MaterialRequest kmr in requests.Where(r => r.Key.Warehouse == warehouse).Select(r => r.Value))
            {
                transferOf[kmr] = (doc.Value!.DocumentId, doc.Value.Number);
            }
        }

        foreach (MaterialRequest kmr in requests.Values)
        {
            (Guid Id, string Number)? transfer = transferOf.TryGetValue(kmr, out (Guid Id, string Number) t) ? t : null;
            Result submitted = kmr.Submit(transfer?.Id, transfer?.Number, now);
            if (submitted.IsFailure)
            {
                return submitted.Error;
            }
        }

        DateOnly? delivery = null;
        if (buys.Count > 0)
        {
            DateOnly earliest = buys.Select(b => byId[b.LineId].PlannedDate).Min();
            delivery = earliest > today ? earliest.AddDays(-1) : today.AddDays(1);
            var poId = Guid.CreateVersion7();
            foreach (MaterialRequest kmr in buyers)
            {
                kmr.AttachPurchase(poId, delivery);
            }

            List<Guid> itemIds = [.. buys.Select(b => b.ItemId).Distinct()];
            Dictionary<Guid, (decimal? Price, string Source)> prices = await RequestMaterialsPlanner.PricesAsync(db, stock, estimator, request.Id, plan.StoreWarehouseId, itemIds, ct);
            db.Outbox().Enqueue(new KitchenPurchaseRequested(
                Guid.CreateVersion7(), time.GetUtcNow(), poId, request.KitchenId, plan.StoreWarehouseId, "KitchenRequest", null, null, null, null,
                [.. itemIds.Select(i => new KitchenPurchaseRequestedLine(i, buys.Where(b => b.ItemId == i).Sum(b => b.Qty), prices.GetValueOrDefault(i).Price is > 0 and var p ? p : null))],
                null, null, request.SeasonId, delivery, request.Id, request.Number));
        }

        foreach (ProductionLine line in lines)
        {
            bool moves = plan.Transfers.Any(t => t.LineId == line.Id);
            bool buysFor = buys.Any(b => b.LineId == line.Id);
            DateOnly? ready = moves ? today.AddDays(1) : null;
            if (buysFor && delivery is { } d)
            {
                ready = ready is { } r && r > d ? r : d;
            }

            if (ready is { } estimated && (line.EstReadyDate is null || line.EstReadyDate < estimated))
            {
                line.SetEstReadyDate(estimated);
            }
        }

        return Result.Success();
    }
#pragma warning restore AMS0002
}
