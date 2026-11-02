using System.Globalization;
using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Extras;

/// <summary>
/// KX: the documents an approved extra owns, kept in step with it - one place for the C9 conditions and the R2/R3
/// adjustments, shared by cancel, reduce, the order-cancel cascade and the PO inbox handlers:
/// <list type="bullet">
/// <item>what the extra's requests hold comes from <see cref="ExtraRequests.OutstandingAsync"/> (KXF-1) - never from
/// <c>ProductionExtra.MaterialRequestId</c>, which is only "the request raised at approval", kept for display;</item>
/// <item><see cref="CancelOpenRequestsAsync"/>: the extra's Draft/Submitted requests with nothing issued are cancelled, and
/// the order links of ALL its requests (Rejected and Cancelled included, KXF-2/H2) superseded FIRST, so the order is not
/// held in MaterialsRejected by a request nobody needs (R2);</item>
/// <item><see cref="LowerSideAsync"/> (KXF-1): one side's live requests are lowered to a target (never raised, never below
/// what was issued - the oldest request keeps its quantity first); a request left fully issued → Closed; one left with
/// nothing → cancelled like above (R2);</item>
/// <item><see cref="RemoveOrShrinkLineAsync"/>: the order line follows the extra (R3: planned down, actual = min); a line
/// that would reach 0 is DELETED (C9 - a 0 line fails Produce), after the extra's history row records its last quantities.
/// A recorded BR-007 exception, like a Draft receipt line: the line moved no stock, the extra and its history keep the
/// quantities.</item>
/// </list>
/// <para><b>AMS0002-exempt, per-method</b> (Kitchen's non-handler-helper list): every caller holds the extra's row lock after
/// passing its kitchen scope gate, or is a system-authored inbox reaction; only the extra's own rows are read.</para>
/// </summary>
internal static class ExtraDocuments
{
#pragma warning disable AMS0002 // the caller holds the extra's lock after its kitchen scope gate, or is system-authored - see class doc comment
    /// <summary>KXF-2 (H2): the extra is going away (cancel, order-cancel cascade) - its Draft/Submitted requests with
    /// nothing issued are cancelled, and the active order links of EVERY request with its <c>SourceExtraId</c> -
    /// Rejected and Cancelled ones included - are superseded first, so a rejection nobody will re-request no longer holds
    /// the order in MaterialsRejected.</summary>
    public static async Task<int> CancelOpenRequestsAsync(KitchenDbContext db, ProductionExtra extra, CancellationToken ct)
    {
        await SupersedeLinksAsync(db, extra.Id, null, ct);
        List<MaterialRequest> open = await db.MaterialRequests
            .Where(r => r.SourceExtraId == extra.Id && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted))
            .ToListAsync(ct);
        foreach (MaterialRequest request in open)
        {
            await CancelRequestAsync(db, request, ct);
        }

        return open.Count;
    }

    /// <summary>KXF-2 (H2): after a reduce, a side that needs nothing more no longer waits on its Rejected or Cancelled
    /// requests - their active order links are superseded (the links stay, inactive, as history). Covered by
    /// <see cref="CancelOpenRequestsAsync"/>'s pragma: same callers, same extra.</summary>
    public static async Task SupersedeDeadLinksAsync(KitchenDbContext db, Guid extraId, bool purchaseSide, CancellationToken ct) =>
        await SupersedeLinksAsync(db, extraId, purchaseSide, ct, deadOnly: true);

    private static async Task SupersedeLinksAsync(KitchenDbContext db, Guid extraId, bool? purchaseSide, CancellationToken ct, bool deadOnly = false)
    {
        IQueryable<MaterialRequest> requests = db.MaterialRequests.Where(r => r.SourceExtraId == extraId);
        if (purchaseSide is { } purchase)
        {
            requests = purchase ? requests.Where(r => r.SourcePurchaseOrderId != null) : requests.Where(r => r.SourcePurchaseOrderId == null);
        }

        if (deadOnly)
        {
            requests = requests.Where(r => r.Status == MaterialRequestStatus.Rejected || r.Status == MaterialRequestStatus.Cancelled);
        }

        List<ProductionOrderRequest> links = await db.ProductionOrderRequests
            .Where(l => l.IsActive && requests.Any(r => r.Id == l.MaterialRequestId))
            .ToListAsync(ct);
        foreach (ProductionOrderRequest link in links)
        {
            link.Supersede();
        }
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // the caller holds the extra's lock after its kitchen scope gate - see class doc comment
    /// <summary>KXF-1: lowers one side's LIVE requests so the side holds <paramref name="target"/> (issued over every request
    /// + the live open remainder). Never raises a line and never goes below its issued quantity; the oldest request keeps its
    /// quantity first. A request whose lines are then fully issued is Closed; one left with nothing (nothing issued) is
    /// cancelled, its order links superseded first. Returns the requests touched, for the extra's history note.</summary>
    public static async Task<IReadOnlyList<string>> LowerSideAsync(KitchenDbContext db, ExtraRequests.Side side, decimal target, CancellationToken ct)
    {
        decimal keep = Math.Max(0, target - side.Issued);
        List<string> touched = [];
        foreach (IGrouping<Guid, ExtraRequests.RequestRow> group in side.Rows.Where(r => r.IsLive).GroupBy(r => r.RequestId))
        {
            MaterialRequest request = await db.MaterialRequests.FirstAsync(r => r.Id == group.Key, ct);
            List<MaterialRequestLine> lines = await db.MaterialRequestLines.Where(l => l.RequestId == group.Key).ToListAsync(ct);
            bool changed = false;
            bool anyLeft = false;
            foreach (MaterialRequestLine line in lines.Where(l => group.Any(g => g.LineId == l.Id)))
            {
                decimal open = Math.Max(0, line.RequestedQty - line.IssuedQty);
                decimal kept = Math.Min(open, keep);
                keep -= kept;
                decimal requested = line.IssuedQty + kept;
                if (requested < line.RequestedQty && requested > 0)
                {
                    line.LowerRequested(requested).ThrowIfFailed();
                    changed = true;
                }
                else if (requested < line.RequestedQty)
                {
                    changed = true;
                    continue;
                }

                anyLeft = true;
            }

            if (!changed)
            {
                continue;
            }

            touched.Add(request.Number);
            decimal issued = lines.Sum(l => l.IssuedQty);
            if (!anyLeft && issued == 0)
            {
                await CancelRequestAsync(db, request, ct);
            }
            else if (issued > 0 && lines.All(l => l.IssuedQty >= l.RequestedQty))
            {
                request.Close();
            }

            request.MarkLinesChanged();
        }

        return touched;
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // the caller holds the extra's lock after its kitchen scope gate, or is system-authored - see class doc comment
    /// <summary>Lowers the extra's order line to <paramref name="plannedQty"/>; at 0 or less the line is deleted (C9) and
    /// the extra's history records <paramref name="reason"/> with the line's last quantities. The extra's system notes are
    /// written in Arabic (the review's own wording for them; the extra's history is read only by the extras screens).</summary>
    public static async Task RemoveOrShrinkLineAsync(KitchenDbContext db, ProductionExtra extra, decimal plannedQty, string reason, CancellationToken ct)
    {
        if (extra.ProductionOrderLineId is not { } lineId)
        {
            return;
        }

        ProductionOrderLine? line = await db.ProductionOrderLines.FirstOrDefaultAsync(l => l.Id == lineId, ct);
        if (line is null)
        {
            return;
        }

        if (plannedQty > 0)
        {
            line.ReduceExtra(plannedQty).ThrowIfFailed();
            return;
        }

        extra.DetachLine(string.Create(CultureInfo.InvariantCulture,
            $"حُذف سطر الإنتاج ({reason}): المخطط {line.PlannedQty:0.###}، الفعلي {line.ActualQty:0.###}"));
        db.ProductionOrderLines.Remove(line);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // the caller passed the request's kitchen scope gate and holds the readiness lock - see class doc comment
    /// <summary>KX (C6, X-D21) + KXF-1 (M3, M4): re-requests ONE rejected (or cancelled) Extra request - a new Extra request
    /// on the same side (same <c>SourceExtraId</c> and source PO), Submitted, sized from what that side is STILL short of
    /// (<see cref="ExtraRequests.OutstandingAsync"/>): store side = the extra's store part, purchase side = its purchase
    /// part capped at what the purchase order actually received, minus what the side already holds (issued on any request +
    /// the live open remainder) - never the old request's own remainder (it may have been reduced since). Nothing short → 409
    /// <c>Production.NotRejected</c>. The order's link to the old request is superseded and the order linked to the new one
    /// and re-awaits materials. <c>ProductionExtra.MaterialRequestId</c> is NOT moved (it stays "the approval request"). The
    /// caller holds <c>KitchenReadinessLock</c>; the extra row is locked here (R1). Plan-level re-request never touches Extra
    /// requests (X-D15).</summary>
    public static async Task<SharedKernel.Result<(Guid OrderId, MaterialRequest Request)>> ReRequestAsync(
        KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, MaterialRequest rejected, CancellationToken ct)
    {
        ProductionExtra? extra = rejected.SourceExtraId is { } extraId ? await ExtraLock.LockAsync(db, extraId, ct) : null;
        if (extra is null)
        {
            return SharedKernel.Result.Failure<(Guid, MaterialRequest)>(Domain.Errors.ExtraErrors.NotFound);
        }

        if (extra.Status != ExtraStatus.Approved)
        {
            return SharedKernel.Result.Failure<(Guid, MaterialRequest)>(Domain.Errors.ExtraErrors.NotApproved);
        }

        ExtraRequests.Outstanding outstanding = await ExtraRequests.OutstandingAsync(db, extra.Id, ct);
        bool purchaseSide = rejected.SourcePurchaseOrderId is not null;
        ExtraRequests.Side side = purchaseSide ? outstanding.Purchase : outstanding.Store;
        if (side.Rows.Any(r => r.IsLive && r.SourcePurchaseOrderId == rejected.SourcePurchaseOrderId))
        {
            return SharedKernel.Result.Failure<(Guid, MaterialRequest)>(Domain.Errors.PlanErrors.ShortageRequestExists);
        }

        decimal target = extra.FromStoreQty;
        if (purchaseSide)
        {
            decimal received = (await purchaseOrders.GetLinesAsync(rejected.SourcePurchaseOrderId!.Value, ct))
                .Where(l => l.ProductId == extra.ProductId).Sum(l => l.ReceivedQuantity);
            target = Math.Min(extra.ToPurchaseQty, received);
        }

        decimal quantity = target - side.Committed;
        if (quantity <= 0)
        {
            return SharedKernel.Result.Failure<(Guid, MaterialRequest)>(Domain.Errors.ProductionErrors.NotRejected);
        }

        ProductionOrder order = await db.ProductionOrders.FirstAsync(o => o.Id == extra.ProductionOrderId, ct);
        if (!order.IsOpen)
        {
            return SharedKernel.Result.Failure<(Guid, MaterialRequest)>(Domain.Errors.ExtraErrors.OrderNotOpen);
        }

        string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
        MaterialRequest request = MaterialRequest.CreateForExtra(number, rejected.KitchenId, rejected.NeededBy, extra.PlanId, extra.Id, rejected.SourcePurchaseOrderId).ValueOrThrow();
        request.Submit();
        db.MaterialRequests.Add(request);
        db.MaterialRequestLines.Add(MaterialRequestLine.CreateForExtra(request.Id, extra.ProductId, quantity, extra.Id).ValueOrThrow());

        List<ProductionOrderRequest> links = await db.ProductionOrderRequests
            .Where(l => l.MaterialRequestId == rejected.Id && l.ProductionOrderId == order.Id && l.IsActive).ToListAsync(ct);
        foreach (ProductionOrderRequest link in links)
        {
            link.Supersede();
        }

        db.ProductionOrderRequests.Add(ProductionOrderRequest.Create(order.Id, request.Id).ValueOrThrow());
        if (order.Status is ProductionOrderStatus.MaterialsRejected or ProductionOrderStatus.AwaitingMaterials)
        {
            order.ReawaitMaterials();
        }

        extra.Note(string.Create(CultureInfo.InvariantCulture, $"أُعيد طلب المادة الإضافية ({rejected.Number} ← {number}، {quantity:0.###})"), bySystem: false);
        return SharedKernel.Result.Success((order.Id, request));
    }
#pragma warning restore AMS0002

    /// <summary>Supersedes the request's active order links (so readiness doesn't read a cancelled request as a rejection),
    /// then cancels it.</summary>
    private static async Task CancelRequestAsync(KitchenDbContext db, MaterialRequest request, CancellationToken ct)
    {
        List<ProductionOrderRequest> links = await db.ProductionOrderRequests.Where(l => l.MaterialRequestId == request.Id && l.IsActive).ToListAsync(ct);
        foreach (ProductionOrderRequest link in links)
        {
            link.Supersede();
        }

        request.Cancel();
    }

    public static bool IsOpen(MaterialRequestStatus status) => ExtraRequests.LiveStatuses.Contains(status);

    public static ExtraStatus[] Live => [ExtraStatus.PendingApproval, ExtraStatus.Approved];
}
