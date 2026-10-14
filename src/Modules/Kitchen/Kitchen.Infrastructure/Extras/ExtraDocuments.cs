using System.Globalization;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Extras;

/// <summary>
/// KX: the documents an approved extra owns, kept in step with it - one place for the C9 conditions and the R2/R3
/// adjustments, shared by cancel, reduce, the order-cancel cascade and the PO inbox handlers:
/// <list type="bullet">
/// <item><see cref="IssuedAsync"/>: what was issued on ANY of the extra's requests (its store request and the requests
/// raised when its purchase arrived);</item>
/// <item><see cref="CancelOpenRequestsAsync"/>: the extra's Draft/Submitted requests with nothing issued are cancelled -
/// their order links superseded FIRST, so the order is not marked MaterialsRejected by a request nobody needs (R2);</item>
/// <item><see cref="LowerStoreRequestAsync"/>: the store request asks for <c>max(issued, new store part)</c>; fully issued →
/// Closed; nothing left and nothing issued → cancelled like above (R2);</item>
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
    private static readonly MaterialRequestStatus[] Open = [MaterialRequestStatus.Draft, MaterialRequestStatus.Submitted, MaterialRequestStatus.PartiallyIssued];

    public static async Task<decimal> IssuedAsync(KitchenDbContext db, Guid extraId, CancellationToken ct) =>
        await db.MaterialRequestLines.Where(l => l.ExtraId == extraId).SumAsync(l => l.IssuedQty, ct);

#pragma warning disable AMS0002 // the caller holds the extra's lock after its kitchen scope gate, or is system-authored - see class doc comment
    public static async Task<int> CancelOpenRequestsAsync(KitchenDbContext db, ProductionExtra extra, CancellationToken ct)
    {
        List<MaterialRequest> open = await db.MaterialRequests
            .Where(r => r.SourceExtraId == extra.Id && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted))
            .ToListAsync(ct);
        foreach (MaterialRequest request in open)
        {
            await CancelRequestAsync(db, request, ct);
        }

        return open.Count;
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // the caller holds the extra's lock after its kitchen scope gate - see class doc comment
    public static async Task LowerStoreRequestAsync(KitchenDbContext db, ProductionExtra extra, decimal newStorePart, CancellationToken ct)
    {
        if (extra.MaterialRequestId is not { } requestId)
        {
            return;
        }

        MaterialRequest? request = await db.MaterialRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request is null || !Open.Contains(request.Status))
        {
            return;
        }

        List<MaterialRequestLine> lines = await db.MaterialRequestLines.Where(l => l.RequestId == requestId && l.ExtraId == extra.Id).ToListAsync(ct);
        foreach (MaterialRequestLine line in lines)
        {
            decimal requested = Math.Max(line.IssuedQty, newStorePart);
            if (requested > 0 && requested != line.RequestedQty)
            {
                line.LowerRequested(requested);
            }
        }

        decimal issued = lines.Sum(l => l.IssuedQty);
        if (issued == 0 && newStorePart == 0)
        {
            await CancelRequestAsync(db, request, ct);
        }
        else if (issued > 0 && lines.All(l => l.IssuedQty >= l.RequestedQty))
        {
            request.Close();
        }

        request.MarkLinesChanged();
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
            line.ReduceExtra(plannedQty);
            return;
        }

        extra.DetachLine(string.Create(CultureInfo.InvariantCulture,
            $"حُذف سطر الإنتاج ({reason}): المخطط {line.PlannedQty:0.###}، الفعلي {line.ActualQty:0.###}"));
        db.ProductionOrderLines.Remove(line);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // the caller passed the request's kitchen scope gate and holds the readiness lock - see class doc comment
    /// <summary>KX (C6, X-D21): re-requests ONE rejected (or cancelled) Extra request - a new Extra request for its unissued
    /// remainder, the same <c>SourceExtraId</c> and source PO, Submitted; the order's link to the old request is superseded
    /// and the order linked to the new one and re-awaits materials. The caller holds <c>KitchenReadinessLock</c>; the extra
    /// row is locked here (R1). Plan-level re-request never touches Extra requests (X-D15).</summary>
    public static async Task<SharedKernel.Result<(Guid OrderId, MaterialRequest Request)>> ReRequestAsync(
        KitchenDbContext db, MaterialRequest rejected, CancellationToken ct)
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

        if (await db.MaterialRequests.AnyAsync(r => r.SourceExtraId == extra.Id && r.SourcePurchaseOrderId == rejected.SourcePurchaseOrderId
                && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued), ct))
        {
            return SharedKernel.Result.Failure<(Guid, MaterialRequest)>(Domain.Errors.PlanErrors.ShortageRequestExists);
        }

        List<MaterialRequestLine> oldLines = await db.MaterialRequestLines.Where(l => l.RequestId == rejected.Id).ToListAsync(ct);
        List<(Guid ProductId, decimal Qty)> remaining = [.. oldLines.Select(l => (l.ProductId, Qty: l.RequestedQty - l.IssuedQty)).Where(x => x.Qty > 0)];
        if (remaining.Count == 0)
        {
            return SharedKernel.Result.Failure<(Guid, MaterialRequest)>(Domain.Errors.ProductionErrors.NotRejected);
        }

        ProductionOrder order = await db.ProductionOrders.FirstAsync(o => o.Id == extra.ProductionOrderId, ct);
        if (!order.IsOpen)
        {
            return SharedKernel.Result.Failure<(Guid, MaterialRequest)>(Domain.Errors.ExtraErrors.OrderNotOpen);
        }

        string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
        var request = MaterialRequest.CreateForExtra(number, rejected.KitchenId, rejected.NeededBy, extra.PlanId, extra.Id, rejected.SourcePurchaseOrderId);
        request.Submit();
        db.MaterialRequests.Add(request);
        db.MaterialRequestLines.AddRange(remaining.Select(r => MaterialRequestLine.CreateForExtra(request.Id, r.ProductId, r.Qty, extra.Id)));

        List<ProductionOrderRequest> links = await db.ProductionOrderRequests
            .Where(l => l.MaterialRequestId == rejected.Id && l.ProductionOrderId == order.Id && l.IsActive).ToListAsync(ct);
        foreach (ProductionOrderRequest link in links)
        {
            link.Supersede();
        }

        db.ProductionOrderRequests.Add(ProductionOrderRequest.Create(order.Id, request.Id));
        if (order.Status is ProductionOrderStatus.MaterialsRejected or ProductionOrderStatus.AwaitingMaterials)
        {
            order.ReawaitMaterials();
        }

        if (extra.MaterialRequestId == rejected.Id)
        {
            extra.AttachRequest(request.Id);
        }

        extra.Note($"أُعيد طلب المادة الإضافية ({rejected.Number} ← {number})", bySystem: false);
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

    public static bool IsOpen(MaterialRequestStatus status) => Open.Contains(status);

    public static ExtraStatus[] Live => [ExtraStatus.PendingApproval, ExtraStatus.Approved];
}
