using Kitchen.Domain.Enums;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Extras;

/// <summary>
/// KXF-1 (H1, M3, M4, L5, F3): the ONE place that says what an extra's material requests hold - read from the requests
/// themselves (<c>MaterialRequest.SourceExtraId</c>), never from <c>ProductionExtra.MaterialRequestId</c> (which is only
/// "the request raised at approval", kept for display). Two sides:
/// <list type="bullet">
/// <item><b>Store</b>: requests with <c>SourcePurchaseOrderId IS NULL</c> - the store part raised at approval and its
/// re-requests;</item>
/// <item><b>Purchase</b>: requests with <c>SourcePurchaseOrderId</c> set - raised when the extra's purchase order was
/// received, and their re-requests.</item>
/// </list>
/// Per side: <c>Issued</c> over EVERY request, any status (F3 - goods issued on a request later Closed or Cancelled were still
/// issued); <c>Open</c> = requested − issued over the LIVE requests only (<see cref="LiveStatuses"/>); <c>Committed</c> =
/// issued + open, what the side holds now. <c>Requests</c> keeps every request that ever existed on the purchase side, so
/// "was the purchase received" survives a cleared PO pointer (L5).
/// <para><b>AMS0002-exempt, per-method</b> (Kitchen's non-handler-helper list): every caller (reduce, cancel, re-request,
/// the extra detail, the PO inbox) has already passed the extra's kitchen scope gate, or is a system-authored inbox
/// reaction; only the one extra's own requests are read.</para>
/// </summary>
internal static class ExtraRequests
{
    /// <summary>A request still being worked: Draft, Submitted, PartiallyIssued.</summary>
    public static readonly MaterialRequestStatus[] LiveStatuses =
        [MaterialRequestStatus.Draft, MaterialRequestStatus.Submitted, MaterialRequestStatus.PartiallyIssued];

    internal sealed record RequestRow(Guid RequestId, string Number, MaterialRequestStatus Status, Guid? SourcePurchaseOrderId, Guid LineId, decimal RequestedQty, decimal IssuedQty)
    {
        public bool IsLive => LiveStatuses.Contains(Status);

        public decimal Open => IsLive ? Math.Max(0, RequestedQty - IssuedQty) : 0;
    }

    internal sealed record Side(IReadOnlyList<RequestRow> Rows)
    {
        public decimal Issued => Rows.Sum(r => r.IssuedQty);

        public decimal Open => Rows.Sum(r => r.Open);

        public decimal Committed => Issued + Open;
    }

    internal sealed record Outstanding(Side Store, Side Purchase)
    {
        public decimal Issued => Store.Issued + Purchase.Issued;

        /// <summary>The purchase order ids the purchase side was ever raised for.</summary>
        public IReadOnlyList<Guid> PurchaseOrderIds => [.. Purchase.Rows.Select(r => r.SourcePurchaseOrderId!.Value).Distinct()];
    }

#pragma warning disable AMS0002 // the caller passed the extra's kitchen scope gate, or is system-authored - see class doc comment
    public static async Task<Outstanding> OutstandingAsync(KitchenDbContext db, Guid extraId, CancellationToken ct)
    {
        List<RequestRow> rows = await (
            from r in db.MaterialRequests
            where r.SourceExtraId == extraId
            join l in db.MaterialRequestLines on r.Id equals l.RequestId
            where l.ExtraId == extraId
            orderby r.Number, l.Id
            select new RequestRow(r.Id, r.Number, r.Status, r.SourcePurchaseOrderId, l.Id, l.RequestedQty, l.IssuedQty))
            .ToListAsync(ct);
        return new Outstanding(
            new Side([.. rows.Where(r => r.SourcePurchaseOrderId is null)]),
            new Side([.. rows.Where(r => r.SourcePurchaseOrderId is not null)]));
    }
#pragma warning restore AMS0002
}
