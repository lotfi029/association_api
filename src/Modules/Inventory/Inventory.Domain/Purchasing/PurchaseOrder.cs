using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Purchasing;

/// <summary>
/// KS-A2 (P7): a purchase order - QUANTITIES ONLY, no prices (D4: accounting is deferred). Created by
/// hand, or by the kitchen (<c>KitchenPurchaseRequested</c>, with the Id the kitchen pre-assigned, so
/// the kitchen can store it before the PO exists). <see cref="SupplierId"/> may be empty on a Draft; it
/// is required at <see cref="Send"/>. Receipts linked to a Sent PO count towards its lines; the status
/// follows (PartiallyReceived / Received). A PO with receipts can no longer be cancelled.
/// </summary>
internal sealed class PurchaseOrder : Entity, IAuditable
{
    private PurchaseOrder()
    {
    }

    private PurchaseOrder(
        Guid id, string number, Guid warehouseId, Guid? supplierId, PurchaseOrderSource source,
        string? externalRefType, Guid? externalRefId, string? externalRefNumber, string? notes, Guid? createdByEmployeeId)
        : base(id)
    {
        Number = number;
        WarehouseId = warehouseId;
        SupplierId = supplierId;
        Status = PurchaseOrderStatus.Draft;
        Source = source;
        ExternalRefType = externalRefType;
        ExternalRefId = externalRefId;
        ExternalRefNumber = externalRefNumber;
        Notes = notes;
        CreatedByEmployeeId = createdByEmployeeId;
    }

    public string Number { get; private set; } = null!;
    public Guid WarehouseId { get; private set; }
    public Guid? SupplierId { get; private set; }
    public PurchaseOrderStatus Status { get; private set; }
    public PurchaseOrderSource Source { get; private set; }
    /// <summary>INV3 (D10, ERD §6): the origin of a non-manual order. KV2-K6: a kitchen line purchase sets
    /// <c>ExternalRefType = "KitchenLine"</c> (<see cref="KitchenLineId"/>); manual orders leave it null.</summary>
    public string? ExternalRefType { get; private set; }
    public Guid? ExternalRefId { get; private set; }
    public string? ExternalRefNumber { get; private set; }

    /// <summary>D8: the fund that pays for this order's receipts. Defaults from the destination warehouse's fund and can
    /// be changed while Draft; null on an order made before the change (the warehouse's fund applies).</summary>
    public Guid? FundId { get; private set; }

    public void SetFund(Guid? fundId) => FundId = fundId;

    /// <summary>KV2-K6 (SU-4): the date the kitchen asked the goods for (a kitchen line's purchase); null otherwise.</summary>
    public DateOnly? RequestedDeliveryDate { get; private set; }

    public void SetRequestedDeliveryDate(DateOnly? date) => RequestedDeliveryDate = date;

    /// <summary>KV2-K6: the kitchen production line a kitchen-raised PO serves.</summary>
    public Guid? KitchenLineId => ExternalRefType == KitchenLineRefType ? ExternalRefId : null;

    public const string KitchenLineRefType = "KitchenLine";

    /// <summary>KD-2: the production request a kitchen-raised PO serves (one PO per request, raised at its approval).</summary>
    public Guid? KitchenRequestId => ExternalRefType == KitchenRequestRefType ? ExternalRefId : null;

    public const string KitchenRequestRefType = "KitchenRequest";
    public string? Notes { get; private set; }
    public string? CancelReason { get; private set; }

    /// <summary>Null for a PO the system created from a kitchen request (no acting employee).</summary>
    public Guid? CreatedByEmployeeId { get; private set; }

    public DateTime? SentAtUtc { get; private set; }
    public Guid? SentByEmployeeId { get; private set; }

    /// <summary>KD-3: raised by the kitchen (any non-manual source) - such an order needs the kitchen approval, then the
    /// finance approval (the send).</summary>
    public bool IsKitchenRaised => Source != PurchaseOrderSource.Manual;

    // REVIEW-2026-12 (M3): the KD-3 kitchen-approval and KL-A3 sent-for-approval columns are unmapped (migration
    // ReviewUnmapPurchaseOrderApproval) - kept in the database as history (BR-007), never read or written again.

    public bool IsOpen => Status is PurchaseOrderStatus.Draft or PurchaseOrderStatus.InProgress or PurchaseOrderStatus.PartiallyReceived;

    public static Result<PurchaseOrder> Create(
        Guid id, string number, Guid warehouseId, Guid? supplierId, PurchaseOrderSource source,
        string? externalRefType, Guid? externalRefId, string? externalRefNumber, string? notes, Guid? createdByEmployeeId)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new PurchaseOrder(
            id, number, warehouseId, supplierId, source, externalRefType, externalRefId, externalRefNumber, notes, createdByEmployeeId);
    }

    /// <summary>Draft only - the handler checks the status first.</summary>
    public void UpdateHeader(Guid warehouseId, Guid? supplierId, string? notes)
    {
        WarehouseId = warehouseId;
        SupplierId = supplierId;
        Notes = notes;
    }

    /// <summary>KL-A6 (Q12): the hidden kitchen store is retired - an open order is pointed at the warehouse its goods now go to.</summary>
    public void MoveToWarehouse(Guid warehouseId) => WarehouseId = warehouseId;

    public void Send(Guid employeeId, DateTime nowUtc)
    {
        Status = PurchaseOrderStatus.InProgress;
        SentByEmployeeId = employeeId;
        SentAtUtc = nowUtc;
    }

    public Result Cancel(string reason)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Status = PurchaseOrderStatus.Cancelled;
        CancelReason = reason;

        return Result.Success();
    }

    /// <summary>FIX-1 (A1): close a PartiallyReceived PO with what arrived («إغلاق بالكمية المستلمة»). The lines keep
    /// their received quantity; the status is final (a later receipt cancel is refused, R1).</summary>
    public Result CloseShort(string? reason)
    {
        if (Status != PurchaseOrderStatus.PartiallyReceived)
        {
            return Result.Failure(Errors.PurchaseOrderErrors.NotPartiallyReceived);
        }

        Status = PurchaseOrderStatus.ClosedShort;
        CancelReason = string.IsNullOrWhiteSpace(reason) ? CancelReason : reason.Trim();
        return Result.Success();
    }

    /// <summary>P9: after a linked receipt is confirmed (or cancelled), the status follows the lines -
    /// Received once every line has received at least its quantity, PartiallyReceived when anything
    /// has been received, otherwise back to InProgress.</summary>
    public void RecomputeReceiptStatus(IReadOnlyCollection<PurchaseOrderLine> lines)
    {
        if (Status == PurchaseOrderStatus.ClosedShort)
        {
            return; // FIX-1 (A1): final - the lines keep counting, the status does not move.
        }

        bool all = lines.Count > 0 && lines.All(l => l.ReceivedQuantity >= l.Quantity);
        bool any = lines.Any(l => l.ReceivedQuantity > 0);
        Status = all ? PurchaseOrderStatus.Received : any ? PurchaseOrderStatus.PartiallyReceived : PurchaseOrderStatus.InProgress;
    }

    public void MarkLinesChanged() => Touch();
}

/// <summary>KS-A2 (P7): one product and quantity (18,3) &gt; 0; <see cref="ReceivedQuantity"/> counts what
/// linked receipts delivered - over-receipt is allowed and recorded.</summary>
internal sealed class PurchaseOrderLine : Entity
{
    private PurchaseOrderLine()
    {
    }

    private PurchaseOrderLine(Guid purchaseOrderId, Guid productId, Guid uomId, decimal conversionFactor, decimal quantity, string? notes)
    {
        PurchaseOrderId = purchaseOrderId;
        ProductId = productId;
        UomId = uomId;
        ConversionFactor = conversionFactor;
        Quantity = quantity;
        Notes = notes;
    }

    public Guid PurchaseOrderId { get; private set; }
    /// <summary>INV3: the item (column ItemId).</summary>
    public Guid ProductId { get; private set; }

    /// <summary>INV3 (D10): the line unit and its factor to the item's stock unit, frozen when the line is saved.
    /// <see cref="Quantity"/> and <see cref="ReceivedQuantity"/> are in this unit.</summary>
    public Guid UomId { get; private set; }

    public decimal ConversionFactor { get; private set; } = 1m;

    public decimal Quantity { get; private set; }
    public decimal ReceivedQuantity { get; private set; }

    /// <summary>What a line still brings in, in the item's stock unit; an over-received line brings nothing (never below zero,
    /// so it can't hide what another line of the same item still owes). The one calculation behind the item's «on order»
    /// and the kitchen store's «في الطريق».</summary>
    public static decimal RemainingStockQty(decimal quantity, decimal receivedQuantity, decimal conversionFactor) =>
        Math.Max(0, quantity - receivedQuantity) * conversionFactor;

    public string? Notes { get; private set; }

    /// <summary>SE-A3 (E4, N4): the estimated unit cost when the line was created (read-only information -
    /// no prices are required and no journal is posted). Null means «بلا سعر».</summary>
    public decimal? EstimatedUnitCost { get; private set; }

    public void SetEstimate(decimal? estimatedUnitCost) => EstimatedUnitCost = estimatedUnitCost;

    public static Result<PurchaseOrderLine> Create(Guid purchaseOrderId, Guid productId, Guid uomId, decimal conversionFactor, decimal quantity, string? notes)
    {
        if (quantity <= 0 || conversionFactor <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (uomId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new PurchaseOrderLine(purchaseOrderId, productId, uomId, conversionFactor, quantity, notes);
    }

    public Result Update(decimal quantity, string? notes)
    {
        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Quantity = quantity;
        Notes = notes;

        return Result.Success();
    }

    /// <summary>+ on a confirmed receipt, - on its cancellation (never below zero).</summary>
    public void AddReceived(decimal quantity) => ReceivedQuantity = Math.Max(0, ReceivedQuantity + quantity);
}

/// <summary>NWF (03-schema, D8): one need a purchase-order line buys for, with the missing quantity it counted (stock unit).
/// History only: a need on an open PO is not "live" (06), but its number blocks a delete (D13).</summary>
internal sealed class PurchaseOrderNeed : Entity, IAuditable
{
    private PurchaseOrderNeed()
    {
    }

    public Guid PurchaseOrderLineId { get; private set; }

    /// <summary>A bare Guid into Beneficiaries (no cross-schema FK).</summary>
    public Guid NeedId { get; private set; }

    public decimal Quantity { get; private set; }
    public Guid? CreatedByEmployeeId { get; private set; }

    public static Result<PurchaseOrderNeed> Create(Guid purchaseOrderLineId, Guid needId, decimal quantity, Guid? createdByEmployeeId)
    {
        if (purchaseOrderLineId == Guid.Empty || needId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new PurchaseOrderNeed
        {
            PurchaseOrderLineId = purchaseOrderLineId,
            NeedId = needId,
            Quantity = quantity,
            CreatedByEmployeeId = createdByEmployeeId,
        };
    }
}
