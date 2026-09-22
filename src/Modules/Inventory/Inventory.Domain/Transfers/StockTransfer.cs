using Inventory.Domain.Enums;
using SharedKernel;

namespace Inventory.Domain.Transfers;

/// <summary>FR-TRF-001..004. ADR-INV-004: two-step transfer - dispatch, in transit belonging to
/// neither warehouse, receive. <see cref="DispatchedByEmployeeId"/>/<see cref="ReceivedByEmployeeId"/>
/// are bare <c>Guid</c>s, no navigation to Hr (FR-INT-INV-001).</summary>
internal sealed class StockTransfer : Entity, IAuditable
{
    private StockTransfer()
    {
    }

    private StockTransfer(string transferNumber, Guid sourceWarehouseId, Guid destinationWarehouseId, string? notes)
    {
        TransferNumber = transferNumber;
        SourceWarehouseId = sourceWarehouseId;
        DestinationWarehouseId = destinationWarehouseId;
        Status = TransferStatus.Draft;
        Notes = notes;
    }

    public string TransferNumber { get; private set; } = null!;
    public Guid SourceWarehouseId { get; private set; }
    public Guid DestinationWarehouseId { get; private set; }
    public TransferStatus Status { get; private set; }
    public DateOnly? DispatchDate { get; private set; }
    public Guid? DispatchedByEmployeeId { get; private set; }
    public DateOnly? ReceiptDate { get; private set; }
    public Guid? ReceivedByEmployeeId { get; private set; }
    public string? DiscrepancyReason { get; private set; }
    public string? Notes { get; private set; }

    public static StockTransfer Create(string transferNumber, Guid sourceWarehouseId, Guid destinationWarehouseId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transferNumber);

        if (sourceWarehouseId == Guid.Empty)
        {
            throw new ArgumentException("Source warehouse id is required.", nameof(sourceWarehouseId));
        }

        if (destinationWarehouseId == Guid.Empty)
        {
            throw new ArgumentException("Destination warehouse id is required.", nameof(destinationWarehouseId));
        }

        if (sourceWarehouseId == destinationWarehouseId)
        {
            throw new ArgumentException("Source and destination warehouses must differ.", nameof(destinationWarehouseId));
        }

        return new StockTransfer(transferNumber, sourceWarehouseId, destinationWarehouseId, notes);
    }
}
