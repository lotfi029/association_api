using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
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

    public static Result<StockTransfer> Create(string transferNumber, Guid sourceWarehouseId, Guid destinationWarehouseId, string? notes)
    {
        if (DomainErrors.Blank(transferNumber))
        {
            return DomainErrors.NumberRequired;
        }

        if (sourceWarehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (destinationWarehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (sourceWarehouseId == destinationWarehouseId)
        {
            return DomainErrors.IdRequired;
        }

        return new StockTransfer(transferNumber, sourceWarehouseId, destinationWarehouseId, notes);
    }

    /// <summary>FR-TRF-001/003: the goods leave the source now - the handler decrements source
    /// stock in the same call. Between this and <see cref="Receive"/> the quantity is in transit,
    /// belonging to neither warehouse's available stock (ADR-INV-004).</summary>
    public Result Dispatch(DateOnly dispatchDate, Guid dispatchedByEmployeeId)
    {
        if (dispatchedByEmployeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        Status = TransferStatus.Dispatched;
        DispatchDate = dispatchDate;
        DispatchedByEmployeeId = dispatchedByEmployeeId;

        return Result.Success();
    }

    /// <summary>FR-TRF-004. <paramref name="discrepancyReason"/> is required only when the
    /// handler finds a received-vs-dispatched shortfall on at least one line - validated by the
    /// handler, which is the one comparing quantities.</summary>
    public Result Receive(DateOnly receiptDate, Guid receivedByEmployeeId, string? discrepancyReason)
    {
        if (receivedByEmployeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        Status = TransferStatus.Received;
        ReceiptDate = receiptDate;
        ReceivedByEmployeeId = receivedByEmployeeId;
        DiscrepancyReason = discrepancyReason;

        return Result.Success();
    }

    /// <summary>FR-TRF-003: a Dispatched transfer cancels by returning the goods to the source
    /// (the handler writes the reversing transaction); a Draft transfer has never moved anything,
    /// so cancelling it is a plain status change. No mandatory-reason parameter here - unlike
    /// Receipt/Distribution/Need, FR-TRF-003/005 name no reason requirement for a transfer
    /// cancellation, and this is not assumed from their own precedent.</summary>
    public void Cancel() => Status = TransferStatus.Cancelled;
    /// <summary>INV-FIX-1/H9. Called by every add/update/remove of a Draft line - bumps this
    /// header's own xmin (via SharedKernel.Entity.Touch) with no other state change, so a
    /// document-level action (Confirm, Cancel, Dispatch, Receive) that races a line edit sees a
    /// concurrency conflict instead of silently acting on a document whose lines just
    /// changed.</summary>
    public void MarkLinesChanged() => Touch();
}
