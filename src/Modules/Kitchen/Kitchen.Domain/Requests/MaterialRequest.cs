using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Requests;

/// <summary>
/// KV2 (BRD SU-3): the kitchen's ask, <c>KMR_</c>. Submitting it creates a V3 two-step transfer request (ST Draft) from
/// <see cref="SourceWarehouseId"/> into the kitchen store, carrying the line reference (SU-2). Draft → Submitted →
/// PartiallyFulfilled → Fulfilled, or Rejected / Cancelled / Closed.
/// </summary>
internal sealed class MaterialRequest : Entity, IAuditable, IKitchenScoped
{
    private MaterialRequest()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }
    public Guid SeasonId { get; private set; }
    public Guid? LineId { get; private set; }
    public Guid? ExtraId { get; private set; }
    public Guid SourceWarehouseId { get; private set; }
    public DateOnly NeededBy { get; private set; }
    public MaterialRequestStatus Status { get; private set; }
    public Guid? TransferDocumentId { get; private set; }
    public string? TransferDocumentNumber { get; private set; }
    public string? RejectReason { get; private set; }
    public string? Notes { get; private set; }
    public DateTime? SubmittedAtUtc { get; private set; }

    /// <summary>KV2-K6 (SU-4): the line's purchase raised with this request (id pre-assigned by the kitchen; Inventory creates
    /// the Draft PO from the outbox) and the requested delivery date.</summary>
    public Guid? PurchaseOrderId { get; private set; }
    public DateOnly? RequestedDeliveryDate { get; private set; }

    public void AttachPurchase(Guid purchaseOrderId, DateOnly? requestedDeliveryDate)
    {
        PurchaseOrderId = purchaseOrderId;
        RequestedDeliveryDate = requestedDeliveryDate;
    }

    public bool IsOpen => Status is MaterialRequestStatus.Draft or MaterialRequestStatus.Submitted or MaterialRequestStatus.PartiallyFulfilled;

    public static Result<MaterialRequest> Create(
        string number, Guid kitchenId, Guid seasonId, Guid? lineId, Guid? extraId, Guid sourceWarehouseId, DateOnly neededBy, string? notes)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty || seasonId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (sourceWarehouseId == Guid.Empty)
        {
            return SupplyErrors.SourceRequired;
        }

        return new MaterialRequest
        {
            Number = number,
            KitchenId = kitchenId,
            SeasonId = seasonId,
            LineId = lineId,
            ExtraId = extraId,
            SourceWarehouseId = sourceWarehouseId,
            NeededBy = neededBy,
            Status = MaterialRequestStatus.Draft,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
        };
    }

    /// <summary>SU-3: submitting creates the transfer request (none when the request is a purchase only).</summary>
    public Result Submit(Guid? transferId, string? transferNumber, DateTime nowUtc)
    {
        if (Status != MaterialRequestStatus.Draft)
        {
            return RequestErrors.NotDraft;
        }

        TransferDocumentId = transferId;
        TransferDocumentNumber = transferNumber;
        SubmittedAtUtc = nowUtc;
        Status = MaterialRequestStatus.Submitted;
        return Result.Success();
    }

    /// <summary>Set from the received quantities against the requested ones.</summary>
    public void SetFulfilment(bool complete, bool any)
    {
        if (Status is MaterialRequestStatus.Submitted or MaterialRequestStatus.PartiallyFulfilled)
        {
            Status = complete ? MaterialRequestStatus.Fulfilled : any ? MaterialRequestStatus.PartiallyFulfilled : Status;
        }
    }

    public Result Reject(string reason)
    {
        if (Status != MaterialRequestStatus.Submitted)
        {
            return RequestErrors.NotSubmitted;
        }

        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        RejectReason = reason.Trim();
        Status = MaterialRequestStatus.Rejected;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status is not (MaterialRequestStatus.Draft or MaterialRequestStatus.Submitted))
        {
            return RequestErrors.NotSubmitted;
        }

        Status = MaterialRequestStatus.Cancelled;
        return Result.Success();
    }

    public void Close() => Status = MaterialRequestStatus.Closed;
}

/// <summary>KV2: one item of a material request (stock unit), with what the kitchen received of it.</summary>
internal sealed class MaterialRequestLine : Entity
{
    private MaterialRequestLine()
    {
    }

    public Guid RequestId { get; private set; }
    public Guid ItemId { get; private set; }
    public decimal RequestedQty { get; private set; }
    public decimal ReceivedQty { get; private set; }
    public Guid? TransferLineId { get; private set; }

    /// <summary>KV2-K6 (SU-1): the purchase part of the item and what the purchase receipts brought in of it.</summary>
    public decimal PurchaseQty { get; private set; }
    public decimal PurchaseReceivedQty { get; private set; }

    /// <summary><paramref name="requestedQty"/> = the transfer part, <paramref name="purchaseQty"/> = the purchase part; one of
    /// them is above zero (no zero lines, SU-1).</summary>
    public static Result<MaterialRequestLine> Create(Guid requestId, Guid itemId, decimal requestedQty, decimal purchaseQty = 0m)
    {
        if (requestId == Guid.Empty || itemId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return requestedQty < 0 || purchaseQty < 0 || requestedQty + purchaseQty <= 0
            ? RequestErrors.QuantityMustBePositive
            : new MaterialRequestLine { RequestId = requestId, ItemId = itemId, RequestedQty = requestedQty, PurchaseQty = purchaseQty };
    }

    /// <summary>KD-2: the line's purchase part joins its transfer row of the same item (one row per item).</summary>
    public void AddPurchase(decimal qty) => PurchaseQty += Math.Max(0, qty);

    public void SetPurchaseReceived(decimal qty) => PurchaseReceivedQty = Math.Max(0, qty);

    public void LinkTransferLine(Guid lineId) => TransferLineId = lineId;

    public void SetReceived(decimal qty) => ReceivedQty = qty;
}
