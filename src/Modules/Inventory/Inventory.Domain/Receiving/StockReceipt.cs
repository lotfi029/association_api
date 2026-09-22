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
    public Guid? CancelledByEmployeeId { get; private set; }
    public string? CancelReason { get; private set; }
    public string? Notes { get; private set; }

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
}
