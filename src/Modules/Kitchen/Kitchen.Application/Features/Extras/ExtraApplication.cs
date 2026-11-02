using BuildingBlocks;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Kitchen.Application.Features.Planning;
using Kitchen.Contracts.Events;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

/// <summary>
/// KX (plan §3.4): what an APPROVED extra does, in the caller's transaction - shared by the auto-approval at create and
/// the approver's approval (one place, so both paths do exactly the same):
/// <list type="number">
/// <item>the order line: <c>IsExtra</c>, planned = actual = the quantity, <c>ChargeToOverhead</c> from the charge;</item>
/// <item>the store part (<c>FromStoreQty &gt; 0</c>): an Extra-purpose request, Submitted, one line (with <c>ExtraId</c>),
/// <c>SourceExtraId</c> = the extra (C3), linked to the order (<see cref="ProductionOrderRequest"/>) - readiness then
/// waits on it like any linked request;</item>
/// <item>the purchase part (<c>ToPurchaseQty &gt; 0</c>): a pre-assigned PO id and <see cref="KitchenPurchaseRequested"/>
/// on the outbox with <c>Source = "KitchenExtra"</c> (the event's shape is unchanged) - kept on the extra only, never in the
/// order's single <c>PurchaseOrderId</c> (X-D12); readiness waits while it is open;</item>
/// <item>a Ready order that now waits for a store issue or a purchase goes back to AwaitingMaterials through
/// <see cref="ProductionOrder.ReopenForExtra"/> (a system history row, note <c>extra KXR_…</c>).</item>
/// </list>
/// The caller holds the kitchen row (FOR SHARE) and <c>KitchenReadinessLock</c>, saves, and refreshes readiness.
/// The store for a purchase is resolved first, so a <c>Production.StoreRequired</c> leaves nothing written.
/// <para><b>AMS0002-exempt, per-method</b> (Kitchen's non-handler-helper list): it only adds rows for the one extra and
/// order its caller has already scope-checked.</para>
/// </summary>
internal sealed class ExtraApplication(
    KitchenDbContext db, IKitchenStoreStockReader stores, IWarehouseDirectory warehouses, TimeProvider timeProvider)
{
#pragma warning disable AMS0002 // writes the rows of an extra whose kitchen every caller already passed (EnsureKitchenWritableAsync / KitchenApprovalScope) - see class doc comment
    public async Task<Result> ApplyAsync(
        ProductionExtra extra, ProductionOrder order, ProductionPlan? plan, Guid? storeWarehouseId, CancellationToken ct)
    {
        Guid? store = null;
        if (extra.ToPurchaseQty > 0)
        {
            Result<Guid> resolved = await KitchenPurchaseStore.ResolveAsync(stores, warehouses, order.KitchenId, storeWarehouseId, ct);
            if (resolved.IsFailure)
            {
                return Result.Failure(resolved.Error);
            }

            store = resolved.Value;
        }

        Result<ProductionOrderLine> lineResult = ProductionOrderLine.CreateExtra(order.Id, extra.ProductId, extra.Quantity, extra.Id, extra.ChargeToOverhead).AddTo(db.ProductionOrderLines);
        if (lineResult.IsFailure)
        {
            return lineResult.Error;
        }

        ProductionOrderLine line = lineResult.Value!;
        extra.AttachLine(line.Id);
        order.MarkLinesChanged();

        if (extra.FromStoreQty > 0)
        {
            string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
            DateOnly neededBy = order.ProductionDate ?? plan?.PlanDate ?? OrganizationCalendar.Today(timeProvider);
            Result<MaterialRequest> requestResult = MaterialRequest.CreateForExtra(number, order.KitchenId, neededBy, extra.PlanId, extra.Id, sourcePurchaseOrderId: null);
            if (requestResult.IsFailure)
            {
                return requestResult.Error;
            }

            MaterialRequest request = requestResult.Value!;
            request.Submit();
            db.MaterialRequests.Add(request);
            Result<MaterialRequestLine> materialRequestLine1 = MaterialRequestLine.CreateForExtra(request.Id, extra.ProductId, extra.FromStoreQty, extra.Id).AddTo(db.MaterialRequestLines);
            if (materialRequestLine1.IsFailure)
            {
                return materialRequestLine1.Error;
            }

            Result<ProductionOrderRequest> productionOrderRequest2 = ProductionOrderRequest.Create(order.Id, request.Id).AddTo(db.ProductionOrderRequests);
            if (productionOrderRequest2.IsFailure)
            {
                return productionOrderRequest2.Error;
            }

            extra.AttachRequest(request.Id);
        }

        if (store is { } storeId)
        {
            var purchaseOrderId = Guid.CreateVersion7();
            db.Outbox().Enqueue(new KitchenPurchaseRequested(
                Guid.CreateVersion7(), timeProvider.GetUtcNow(), purchaseOrderId, order.KitchenId, storeId, PurchaseSources.KitchenExtra,
                order.Id, extra.PlanId, order.MealId, Servings: null,
                [new KitchenPurchaseRequestedLine(extra.ProductId, extra.ToPurchaseQty)]));
            extra.AttachPurchaseOrder(purchaseOrderId);
        }

        if (order.Status == ProductionOrderStatus.Ready && (extra.FromStoreQty > 0 || extra.ToPurchaseQty > 0))
        {
            Result reopened = order.ReopenForExtra($"extra {extra.Number}");
            if (reopened.IsFailure)
            {
                return reopened;
            }
        }

        return Result.Success();
    }
#pragma warning restore AMS0002
}
