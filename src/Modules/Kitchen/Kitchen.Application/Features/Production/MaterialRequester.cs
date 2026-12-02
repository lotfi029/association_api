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
/// KV2-K6 (BRD SU-1..SU-4): turns a line's supply plan into ONE material request (<c>KMR_</c>, Submitted, source = the kitchen
/// store). KD-8 (owner, 2026-12-02): a kitchen takes stock only from its own store, so the request is purchase-only - what the
/// store lacks becomes <c>KitchenPurchaseRequested</c> on the outbox with a pre-assigned PO id (Inventory creates the Draft PO
/// after commit). No main-warehouse transfer is ever raised here.
/// No zero lines; nothing already on its way is asked again (the plan subtracts it). Runs only under a caller that took the
/// readiness lock (the store and the line's balances must not move between the plan and the request).
/// </summary>
internal static class MaterialRequester
{
    public const string TransferRefType = "KitchenMaterialRequest";

#pragma warning disable AMS0002 // stages a request for a line the caller already loaded through its kitchen gate
    public static async Task<Result<MaterialRequest>> RequestAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ProductionLine line,
        DateOnly? requestedDeliveryDate, string? notes, TimeProvider time, CancellationToken ct)
    {
        Result<LineSupplyPlan> plan = await SupplyPlanner.BuildAsync(db, stock, purchaseOrders, line, ct);
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        List<SupplyPlanItem> buy = [.. plan.Value!.Items.Where(i => i.Purchase > 0)];
        if (buy.Count == 0)
        {
            return SupplyErrors.NothingToRequest;
        }

        KitchenStoreInfo store = (await stock.GetStoreAsync(line.KitchenId, ct))!;
        DateTime now = time.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(time);
        string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
        Result<MaterialRequest> created = MaterialRequest.Create(number, line.KitchenId, line.SeasonId, line.Id, null, store.WarehouseId, line.PlannedDate, notes);
        if (created.IsFailure)
        {
            return created;
        }

        MaterialRequest request = created.Value!;
        db.MaterialRequests.Add(request);
        foreach (SupplyPlanItem item in buy)
        {
            Result<MaterialRequestLine> row = MaterialRequestLine.Create(request.Id, item.ItemId, 0, item.Purchase);
            if (row.IsFailure)
            {
                return row.Error;
            }

            db.MaterialRequestLines.Add(row.Value!);
        }

        Result submitted = request.Submit(null, null, now);
        if (submitted.IsFailure)
        {
            return submitted.Error;
        }

        var poId = Guid.CreateVersion7();
        DateOnly delivery = requestedDeliveryDate ?? (line.PlannedDate > today ? line.PlannedDate.AddDays(-1) : today.AddDays(1));
        request.AttachPurchase(poId, delivery);
        db.Outbox().Enqueue(new KitchenPurchaseRequested(
            Guid.CreateVersion7(), time.GetUtcNow(), poId, line.KitchenId, store.WarehouseId, "KitchenLine", null, null, line.MealId, line.PlannedServings,
            [.. buy.Select(i => new KitchenPurchaseRequestedLine(i.ItemId, i.Purchase, i.Rate > 0 ? i.Rate : null))],
            line.Id, line.Number, line.SeasonId, delivery));
        if (line.EstReadyDate is null || line.EstReadyDate < delivery)
        {
            line.SetEstReadyDate(delivery);
        }

        return request;
    }
#pragma warning restore AMS0002
}
