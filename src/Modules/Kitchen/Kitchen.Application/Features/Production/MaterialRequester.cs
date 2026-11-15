using BuildingBlocks;
using BuildingBlocks.Outbox;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts.Events;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KV2-K6 (BRD SU-1..SU-4): turns a line's supply plan into ONE material request (<c>KMR_</c>, Submitted):
/// <list type="bullet">
/// <item>the transfer part → an ST Draft from the source warehouse into the kitchen store through <c>IKitchenStockPosting</c>
/// (Inventory dispatches it, the kitchen receives it - two-step, SU-2), referencing the request and the line;</item>
/// <item>the purchase part (when asked) → <c>KitchenPurchaseRequested</c> on the outbox with a pre-assigned PO id; Inventory
/// creates the Draft PO (V3) after commit.</item>
/// </list>
/// No zero lines; nothing already on its way is asked again (the plan subtracts it). Runs only under a caller that took the
/// readiness lock (the store and the line's balances must not move between the plan and the request).
/// </summary>
internal static class MaterialRequester
{
    public const string TransferRefType = "KitchenMaterialRequest";

#pragma warning disable AMS0002 // stages a request for a line the caller already loaded through its kitchen gate
    public static async Task<Result<MaterialRequest>> RequestAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ProductionLine line, Guid sourceWarehouseId, bool purchase,
        DateOnly? requestedDeliveryDate, string? notes, TimeProvider time, CancellationToken ct)
    {
        Result<LineSupplyPlan> plan = await SupplyPlanner.BuildAsync(db, stock, purchaseOrders, line, sourceWarehouseId, ct);
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        List<SupplyPlanItem> transfer = [.. plan.Value!.Items.Where(i => i.FromMain > 0)];
        List<SupplyPlanItem> buy = purchase ? [.. plan.Value.Items.Where(i => i.Purchase > 0)] : [];
        if (transfer.Count == 0 && buy.Count == 0)
        {
            return SupplyErrors.NothingToRequest;
        }

        KitchenStoreInfo store = (await stock.GetStoreAsync(line.KitchenId, ct))!;
        DateTime now = time.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(time);
        string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
        Result<MaterialRequest> created = MaterialRequest.Create(number, line.KitchenId, line.SeasonId, line.Id, null, sourceWarehouseId, line.PlannedDate, notes);
        if (created.IsFailure)
        {
            return created;
        }

        MaterialRequest request = created.Value!;
        db.MaterialRequests.Add(request);
        Dictionary<Guid, MaterialRequestLine> rows = [];
        foreach (SupplyPlanItem item in plan.Value.Items.Where(i => i.FromMain > 0 || purchase && i.Purchase > 0))
        {
            Result<MaterialRequestLine> row = MaterialRequestLine.Create(request.Id, item.ItemId, item.FromMain, purchase ? item.Purchase : 0);
            if (row.IsFailure)
            {
                return row.Error;
            }

            db.MaterialRequestLines.Add(row.Value!);
            rows[item.ItemId] = row.Value!;
        }

        Guid? transferId = null;
        string? transferNumber = null;
        if (transfer.Count > 0)
        {
            Result<KitchenPostedDoc> doc = await stock.CreateTransferRequestAsync(
                db, sourceWarehouseId, store.WarehouseId, [.. transfer.Select(i => new KitchenStockLine(i.ItemId, i.FromMain))],
                new KitchenDocRef(line.KitchenId, line.SeasonId, line.RequestId, line.Id, TransferRefType, request.Id, request.Number), ct);
            if (doc.IsFailure)
            {
                return doc.Error;
            }

            transferId = doc.Value!.DocumentId;
            transferNumber = doc.Value.Number;
            foreach (KitchenPostedLine posted in doc.Value.Lines)
            {
                rows.GetValueOrDefault(posted.ItemId)?.LinkTransferLine(posted.DocumentLineId);
            }
        }

        Result submitted = request.Submit(transferId, transferNumber, now);
        if (submitted.IsFailure)
        {
            return submitted.Error;
        }

        DateOnly? ready = transfer.Count > 0 ? today.AddDays(1) : null;
        if (buy.Count > 0)
        {
            var poId = Guid.CreateVersion7();
            DateOnly delivery = requestedDeliveryDate ?? (line.PlannedDate > today ? line.PlannedDate.AddDays(-1) : today.AddDays(1));
            request.AttachPurchase(poId, delivery);
            db.Outbox().Enqueue(new KitchenPurchaseRequested(
                Guid.CreateVersion7(), time.GetUtcNow(), poId, line.KitchenId, store.WarehouseId, "KitchenLine", null, null, line.MealId, line.PlannedServings,
                [.. buy.Select(i => new KitchenPurchaseRequestedLine(i.ItemId, i.Purchase, i.Rate > 0 ? i.Rate : null))],
                line.Id, line.Number, line.SeasonId, delivery));
            ready = ready is { } r && r > delivery ? r : delivery;
        }

        if (ready is { } estimated && (line.EstReadyDate is null || line.EstReadyDate < estimated))
        {
            line.SetEstReadyDate(estimated);
        }

        return request;
    }
#pragma warning restore AMS0002
}
