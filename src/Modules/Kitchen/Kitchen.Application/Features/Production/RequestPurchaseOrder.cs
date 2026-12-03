using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Events;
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
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KPW (owner decision 3, "full flexibility"): buy what the chosen lines still lack, from the request's ONE plan
/// (<see cref="RequestMaterialsPlanner"/>, which already subtracts what is on its way).
/// <list type="bullet">
/// <item>One purchase-only material request (<c>KMR_</c>, Submitted, source = the kitchen store) per line - it records which
/// production line each purchase-order line is for, and the PO inbox fills the lines through it.</item>
/// <item>A new Draft PO (<c>KitchenPurchaseRequested</c>, the id pre-assigned), or lines added to an existing Draft PO of the
/// kitchen store (<c>AppendToExisting</c>): many requests per PO and many POs per request. A supplier is optional.</item>
/// </list>
/// Only approved lines waiting for materials (or ready) are bought for; none left to buy → 409 <c>Supply.NothingToBuy</c>.
/// Lock order: the kitchen row (scope gate) → the readiness lock → the writes.
/// </summary>
internal sealed class CreateRequestPurchaseOrderHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders,
    ISupplierDirectory suppliers, IUnitCostEstimator estimator, ICurrentUser currentUser, TimeProvider time) : ICommandHandler<CreateRequestPurchaseOrderCommand, RequestPurchaseResult>
{
    public async Task<Result<RequestPurchaseResult>> HandleAsync(CreateRequestPurchaseOrderCommand command, CancellationToken ct = default)
    {
        ProductionRequest? request = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r => r.Id == command.RequestId, ct);
        if (request is null)
        {
            return ProductionRequestErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, request.KitchenId, ct);
        // KPW: the chosen supplier, else the request's default, else the seeded «الجمعية».
        Guid supplierId = command.SupplierId ?? request.SupplierId ?? SystemSuppliers.Association;
        SupplierRef? supplier = (await suppliers.GetAsync([supplierId], ct)).FirstOrDefault();
        if (supplier is not { IsActive: true })
        {
            return SupplyErrors.SupplierInvalid;
        }

        List<ProductionLine> lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext)
            .Where(l => l.RequestId == request.Id && l.ApprovedAtUtc != null).OrderBy(l => l.Number).ToListAsync(ct);
        lines = [.. lines.Where(l => LineStatusView.Display(l.Status) is ProductionLineStatus.AwaitingMaterials or ProductionLineStatus.Ready)];
        if (command.LineIds is { Count: > 0 } chosen)
        {
            if (chosen.Any(id => lines.All(l => l.Id != id)))
            {
                return SupplyErrors.LineNotPurchasable;
            }

            lines = [.. lines.Where(l => chosen.Contains(l.Id))];
        }

        Result<RequestPlan> built = await RequestMaterialsPlanner.BuildAsync(db, stock, purchaseOrders, request, ct);
        if (built.IsFailure)
        {
            return built.Error;
        }

        RequestPlan plan = built.Value!;
        var byId = lines.ToDictionary(l => l.Id);
        List<LinePurchasePart> buys = [.. plan.Purchases.Where(p => byId.ContainsKey(p.LineId) && p.Qty > 0)];
        if (buys.Count == 0)
        {
            return SupplyErrors.NothingToBuy;
        }

        Guid poId;
        bool append = command.PurchaseOrderId is not null;
        if (command.PurchaseOrderId is { } existingId)
        {
            PurchaseOrderRef? po = (await purchaseOrders.GetAsync([existingId], ct)).FirstOrDefault();
            if (po is null || po.Status != "Draft" || po.WarehouseId != plan.StoreWarehouseId)
            {
                return SupplyErrors.PurchaseOrderNotDraft;
            }

            poId = existingId;
        }
        else
        {
            poId = Guid.CreateVersion7();
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(time);
        DateOnly earliest = buys.Select(b => byId[b.LineId].PlannedDate).Min();
        DateOnly delivery = earliest > today ? earliest.AddDays(-1) : today.AddDays(1);
        foreach (IGrouping<Guid, LinePurchasePart> forLine in buys.GroupBy(b => b.LineId))
        {
            ProductionLine line = byId[forLine.Key];
            string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
            Result<MaterialRequest> created = MaterialRequest.Create(
                number, line.KitchenId, line.SeasonId, line.Id, null, plan.StoreWarehouseId, line.PlannedDate, $"شراء لطلب الإنتاج {request.Number}");
            if (created.IsFailure)
            {
                return created.Error;
            }

            MaterialRequest kmr = created.Value!;
            db.MaterialRequests.Add(kmr);
            foreach (IGrouping<Guid, LinePurchasePart> item in forLine.GroupBy(b => b.ItemId))
            {
                Result<MaterialRequestLine> row = MaterialRequestLine.Create(kmr.Id, item.Key, 0, item.Sum(b => b.Qty));
                if (row.IsFailure)
                {
                    return row.Error;
                }

                db.MaterialRequestLines.Add(row.Value!);
            }

            Result submitted = kmr.Submit(null, null, now);
            if (submitted.IsFailure)
            {
                return submitted.Error;
            }

            kmr.AttachPurchase(poId, delivery);
            if (line.EstReadyDate is null || line.EstReadyDate < delivery)
            {
                line.SetEstReadyDate(delivery);
            }
        }

        List<Guid> itemIds = [.. buys.Select(b => b.ItemId).Distinct()];
        Dictionary<Guid, (decimal? Price, string Source)> prices = await RequestMaterialsPlanner.PricesAsync(db, stock, estimator, request.Id, plan.StoreWarehouseId, itemIds, ct);
        db.Outbox().Enqueue(new KitchenPurchaseRequested(
            Guid.CreateVersion7(), time.GetUtcNow(), poId, request.KitchenId, plan.StoreWarehouseId, "KitchenRequest", null, null, null, null,
            [.. itemIds.Select(i => new KitchenPurchaseRequestedLine(i, buys.Where(b => b.ItemId == i).Sum(b => b.Qty), prices.GetValueOrDefault(i).Price is > 0 and var p ? p : null))],
            null, null, request.SeasonId, delivery, request.Id, request.Number, supplierId, append ? true : null,
            Guid.TryParse(currentUser.UserId, out Guid me) ? me : null));
        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, request.KitchenId, ct);
        await db.SaveChangesAsync(ct);

        return new RequestPurchaseResult(poId, append, delivery,
            [.. buys.GroupBy(b => (b.LineId, b.ItemId)).Select(g => new RequestPurchaseLine(g.Key.LineId, byId[g.Key.LineId].Number, g.Key.ItemId, g.Sum(b => b.Qty)))]);
    }
}
