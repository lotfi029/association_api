using Inventory.Domain.Enums;
using SharedKernel;

namespace Inventory.Domain.Returns;

/// <summary>FR-RET-001 (D-INV-003d). Exactly one of <see cref="BeneficiaryId"/>/
/// <see cref="SupplierId"/> is set, matching <see cref="Direction"/> - enforced here at
/// construction and again by this session's own database CHECK constraint (belt and suspenders,
/// matching the source's own <c>CK_Ret_DirectionParty</c>). <see cref="PerformedByEmployeeId"/> is
/// a bare <c>Guid</c>, no navigation to Hr (FR-INT-INV-001).</summary>
internal sealed class StockReturn : Entity, IAuditable
{
    private StockReturn()
    {
    }

    private StockReturn(
        string returnNumber, ReturnDirection direction, Guid? beneficiaryId, Guid? supplierId, Guid warehouseId,
        DateOnly returnDate, string reason, Guid performedByEmployeeId, Guid? sourceDistributionId, string? notes)
    {
        ReturnNumber = returnNumber;
        Direction = direction;
        BeneficiaryId = beneficiaryId;
        SupplierId = supplierId;
        WarehouseId = warehouseId;
        ReturnDate = returnDate;
        Reason = reason;
        Status = ReturnStatus.Draft;
        PerformedByEmployeeId = performedByEmployeeId;
        SourceDistributionId = sourceDistributionId;
        Notes = notes;
    }

    public string ReturnNumber { get; private set; } = null!;
    public ReturnDirection Direction { get; private set; }
    public Guid? BeneficiaryId { get; private set; }
    public Guid? SupplierId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public DateOnly ReturnDate { get; private set; }
    public string Reason { get; private set; } = null!;
    public ReturnStatus Status { get; private set; }
    public Guid PerformedByEmployeeId { get; private set; }
    public Guid? SourceDistributionId { get; private set; }
    public string? Notes { get; private set; }
    public Guid? ConfirmedByEmployeeId { get; private set; }
    public Guid? CancelledByEmployeeId { get; private set; }
    public string? CancelReason { get; private set; }

    public static StockReturn Create(
        string returnNumber, ReturnDirection direction, Guid? beneficiaryId, Guid? supplierId, Guid warehouseId,
        DateOnly returnDate, string reason, Guid performedByEmployeeId, Guid? sourceDistributionId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(returnNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (performedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Performed-by employee id is required.", nameof(performedByEmployeeId));
        }

        bool directionMatchesParty = direction switch
        {
            ReturnDirection.FromBeneficiary => beneficiaryId is { } b && b != Guid.Empty && supplierId is null,
            ReturnDirection.ToSupplier => supplierId is { } s && s != Guid.Empty && beneficiaryId is null,
            _ => false,
        };

        if (!directionMatchesParty)
        {
            throw new ArgumentException("Exactly one of beneficiary or supplier must be set, matching the direction.", nameof(direction));
        }

        return new StockReturn(returnNumber, direction, beneficiaryId, supplierId, warehouseId, returnDate, reason, performedByEmployeeId, sourceDistributionId, notes);
    }

    /// <summary>FR-RET-003: confirmation is otherwise identical in shape to a receipt or
    /// distribution confirmation.</summary>
    public void Confirm(Guid confirmedByEmployeeId)
    {
        if (confirmedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Confirming employee id is required.", nameof(confirmedByEmployeeId));
        }

        Status = ReturnStatus.Confirmed;
        ConfirmedByEmployeeId = confirmedByEmployeeId;
    }

    /// <summary>Mandatory reason, matching Receipt's own cancel shape (N6) - Returns' own FR text
    /// names no cancellation detail of its own beyond the <c>Inventory.Returns.Cancel</c>
    /// permission and the <c>StockReturnCancelled</c> audit event, so this follows the module's
    /// established every-other-confirmable-document convention rather than inventing a
    /// reason-less shape.</summary>
    public void Cancel(Guid cancelledByEmployeeId, string reason)
    {
        if (cancelledByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Cancelling employee id is required.", nameof(cancelledByEmployeeId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        Status = ReturnStatus.Cancelled;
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
