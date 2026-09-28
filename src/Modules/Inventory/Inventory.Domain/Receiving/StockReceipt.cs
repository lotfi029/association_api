using Inventory.Domain.Enums;
using SharedKernel;

namespace Inventory.Domain.Receiving;

/// <summary>FR-RCV-001..006. <see cref="ContributionKindId"/> (plan §2.6, owner decision
/// 2026-09-22) is required and selected alongside the warehouse and the supplier/donor on the
/// same draft - confirmation is rejected (N6) if the chosen kind does not route to inventory.
/// <see cref="ReceivedByEmployeeId"/>/<see cref="CancelledByEmployeeId"/> are bare
/// <c>Guid</c>s, no navigation to Hr (FR-INT-INV-001).</summary>
internal sealed class StockReceipt : Entity, IAuditable
{
    private StockReceipt()
    {
    }

    private StockReceipt(
        string receiptNumber, Guid supplierId, Guid warehouseId, Guid contributionKindId, DateOnly receiptDate,
        string? referenceNumber, Guid receivedByEmployeeId, string? notes)
    {
        ReceiptNumber = receiptNumber;
        SupplierId = supplierId;
        WarehouseId = warehouseId;
        ContributionKindId = contributionKindId;
        ReceiptDate = receiptDate;
        ReferenceNumber = referenceNumber;
        Status = ReceiptStatus.Draft;
        ReceivedByEmployeeId = receivedByEmployeeId;
        Notes = notes;
    }

    public string ReceiptNumber { get; private set; } = null!;
    public Guid SupplierId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public Guid ContributionKindId { get; private set; }
    public DateOnly ReceiptDate { get; private set; }
    public string? ReferenceNumber { get; private set; }
    public ReceiptStatus Status { get; private set; }
    public Guid ReceivedByEmployeeId { get; private set; }
    public Guid? ConfirmedByEmployeeId { get; private set; }
    public Guid? CancelledByEmployeeId { get; private set; }
    public string? CancelReason { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>KS-A2 (P9): the purchase order this receipt delivers against (optional). On confirm its
    /// lines count towards the PO's lines; on cancellation of a confirmed receipt they are reversed.</summary>
    public Guid? PurchaseOrderId { get; private set; }

    public void LinkPurchaseOrder(Guid? purchaseOrderId) => PurchaseOrderId = purchaseOrderId;

    /// <summary>SE-A1 (N4): the kitchen's Active season when the receipt goes into a kitchen store (bare
    /// Guid into <c>kit.Seasons</c>); null for a main warehouse.</summary>
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid? seasonId) => SeasonId = seasonId;

    public static StockReceipt Create(
        string receiptNumber, Guid supplierId, Guid warehouseId, Guid contributionKindId, DateOnly receiptDate,
        string? referenceNumber, Guid receivedByEmployeeId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(receiptNumber);

        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("Supplier id is required.", nameof(supplierId));
        }

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (contributionKindId == Guid.Empty)
        {
            throw new ArgumentException("Contribution kind id is required.", nameof(contributionKindId));
        }

        if (receivedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Received-by employee id is required.", nameof(receivedByEmployeeId));
        }

        return new StockReceipt(receiptNumber, supplierId, warehouseId, contributionKindId, receiptDate, referenceNumber, receivedByEmployeeId, notes);
    }

    /// <summary>FR-RCV-004: a Draft header is freely editable. The caller (handler) checks
    /// <see cref="Status"/> before calling this - not re-checked here, matching this module's own
    /// established shape (<c>Beneficiary.Update</c>, <c>Supplier.Update</c>) of leaving state-guard
    /// checks to the handler, which already has the richer context (permission, scope) to produce
    /// the right error.</summary>
    public void UpdateHeader(Guid supplierId, Guid warehouseId, Guid contributionKindId, DateOnly receiptDate, string? referenceNumber, string? notes)
    {
        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("Supplier id is required.", nameof(supplierId));
        }

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (contributionKindId == Guid.Empty)
        {
            throw new ArgumentException("Contribution kind id is required.", nameof(contributionKindId));
        }

        SupplierId = supplierId;
        WarehouseId = warehouseId;
        ContributionKindId = contributionKindId;
        ReceiptDate = receiptDate;
        ReferenceNumber = referenceNumber;
        Notes = notes;
    }

    /// <summary>FR-RCV-005. The handler owns the one-transaction batch/stock/ledger work; this
    /// method only records the header's own side of confirmation.</summary>
    public void Confirm(Guid confirmedByEmployeeId)
    {
        if (confirmedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Confirming employee id is required.", nameof(confirmedByEmployeeId));
        }

        Status = ReceiptStatus.Confirmed;
        ConfirmedByEmployeeId = confirmedByEmployeeId;
    }

    /// <summary>FR-RCV-006: mandatory reason, terminal.</summary>
    public void Cancel(Guid cancelledByEmployeeId, string reason)
    {
        if (cancelledByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Cancelling employee id is required.", nameof(cancelledByEmployeeId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        Status = ReceiptStatus.Cancelled;
        CancelledByEmployeeId = cancelledByEmployeeId;
        CancelReason = reason;
    }
    /// <summary>INV-FIX-1/H9. Called by every add/update/remove of a Draft line - bumps this
    /// header's own xmin (via SharedKernel.Entity.Touch) with no other state change, so a
    /// document-level action (Confirm, Cancel, Dispatch, Receive) that races a line edit sees a
    /// concurrency conflict instead of silently acting on a document whose lines just
    /// changed.</summary>
    public void MarkLinesChanged() => Touch();
}
