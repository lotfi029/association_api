using BuildingBlocks;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Kitchen.Contracts.Events;
using Kitchen.Domain.Deliveries;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.IntegrationEvents;

/// <summary>K5. The first real <see cref="IIntegrationEventHandler{T}"/> consumer in this
/// codebase (K0's own research pass found zero before this). Stages its writes on
/// <see cref="KitchenDbContext"/> and does NOT call <c>SaveChangesAsync</c> itself -
/// <c>InboxDedupeDecorator</c> owns the single commit, alongside the dedupe row, per its own
/// documented contract.
/// <para>
/// <b>R9's own business-vs-transient rule</b>: every branch below returns quietly for a BUSINESS
/// state (the source request no longer exists, is in a terminal status, or the kitchen is
/// inactive) - K0 disagreement 8's own shape: the delivery is still created and
/// <c>IssuedQty</c> still grows, only the request's own STATUS recompute is skipped, with
/// <see cref="KitchenDelivery.HandlerNote"/> recording why. A genuinely TRANSIENT failure (a lock
/// timeout, an xmin conflict) is never caught here - it propagates out of this method, through
/// <c>InboxDedupeDecorator</c>, to <c>OutboxProcessor</c>'s own catch block, which records
/// attempts/error and lets the next sweep retry. Catching it here would silently turn a real
/// infrastructure failure into a permanently-skipped delivery.
/// </para>
/// <para>
/// <b>AMS0002-exempt, per-method</b>: reads/writes <c>DbSet&lt;MaterialRequest&gt;</c>/
/// <c>DbSet&lt;KitchenDelivery&gt;</c> (both kitchen-scoped types, K2) with no
/// <c>ApplyKitchenScope</c>/<c>EnsureKitchenWritableAsync</c> call - this is a system-authored
/// reaction to an event that already passed every gate on the Inventory side, acting on behalf of
/// no particular caller, the same shape as <c>AdminSeeder</c>/<c>LowStockJob</c>'s own established
/// exemption. Kitchen's non-handler-helper AMS0002 list: 3 classes now
/// (<c>KitchenScopeExtensions</c>, <c>KitchenRequestReader</c>, this class).
/// </para>
/// </summary>
internal sealed class MaterialsIssuedToKitchenHandler(KitchenDbContext db, TimeProvider timeProvider, IPurchaseOrderDirectory purchaseOrders)
    : IIntegrationEventHandler<MaterialsIssuedToKitchen>
{
#pragma warning disable AMS0002 // system-authored reaction to an already-gated event, not a caller-driven request - see class doc comment above
    public async Task HandleAsync(MaterialsIssuedToKitchen @event, CancellationToken ct)
    {
        // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
        await KitchenReadinessLock.AcquireAsync(db, @event.KitchenId, ct);
        string number = await DocumentNumbering.NextAsync(db, "kdl_number_seq", "KDL", 6, ct);

        MaterialRequest? request = null;
        string? handlerNote = null;
        bool statusBlocked = false;

        if (@event.RequestId is { } requestId)
        {
            request = await db.MaterialRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
            KitchenSite? kitchenSite = await db.Kitchens.FirstOrDefaultAsync(k => k.Id == @event.KitchenId, ct);
            bool kitchenActive = kitchenSite is not null && kitchenSite.IsActive;

            if (request is null)
            {
                handlerNote = "Source request no longer exists at delivery time.";
                statusBlocked = true;
            }
            else if (request.Status is MaterialRequestStatus.Rejected or MaterialRequestStatus.Cancelled or MaterialRequestStatus.Closed)
            {
                handlerNote = $"Request status was already {request.Status} at delivery time - issued quantity recorded, status left unchanged.";
                statusBlocked = true;
            }
            else if (!kitchenActive)
            {
                handlerNote = "Kitchen was inactive at delivery time - issued quantity recorded, status left unchanged.";
                statusBlocked = true;
            }
        }

        KitchenDelivery delivery = KitchenDelivery.Create(number, @event.KitchenId, @event.IssueId, @event.IssueNumber, @event.WarehouseId, @event.RequestId, handlerNote).ValueOrThrow();
        db.KitchenDeliveries.Add(delivery);

        foreach (MaterialsIssuedToKitchenLine line in @event.Lines)
        {
            db.KitchenDeliveryLines.Add(KitchenDeliveryLine.Create(
                delivery.Id, line.ProductId, line.BatchId, line.BatchNumber, line.ExpiryDate, line.UnitValue, line.Quantity).ValueOrThrow());
        }

        // D-KIT-21: IssuedQty grows on matching lines regardless of the block above (the physical
        // issue already happened); extra products the request never asked for appear on the
        // delivery only, never on a MaterialRequestLine.
        if (request is not null)
        {
            List<MaterialRequestLine> lines = await db.MaterialRequestLines.Where(l => l.RequestId == request.Id).ToListAsync(ct);
            foreach (MaterialsIssuedToKitchenLine eventLine in @event.Lines)
            {
                // RV4 (KIT-L4): spread over every line of the product (legacy requests may hold duplicates - add-line
                // refuses them since RV4): fill each up to its requested quantity in order, the rest on the last one.
                List<MaterialRequestLine> matching = [.. lines.Where(l => l.ProductId == eventLine.ProductId)];
                decimal left = eventLine.Quantity;
                for (int i = 0; i < matching.Count && left > 0; i++)
                {
                    decimal take = i == matching.Count - 1 ? left : Math.Min(left, Math.Max(0, matching[i].RequestedQty - matching[i].IssuedQty));
                    if (take > 0)
                    {
                        matching[i].AddIssuedQuantity(take);
                        left -= take;
                    }
                }
            }

            if (!statusBlocked)
            {
                bool allFulfilled = lines.Count > 0 && lines.All(l => l.IssuedQty >= l.RequestedQty);
                bool anyIssued = lines.Any(l => l.IssuedQty > 0);
                request.SetStatus(allFulfilled ? MaterialRequestStatus.Issued : anyIssued ? MaterialRequestStatus.PartiallyIssued : request.Status);
            }

            // KW-A (K5): cheap - the delivery just created is still Pending, so this can only
            // record a rejection, never make an order Ready (that waits for the kitchen's receive).
            await ProductionReadinessService.RefreshForRequestAsync(db, purchaseOrders, request.Id, OrganizationCalendar.Today(timeProvider), ct);
        }
    }
#pragma warning restore AMS0002
}
