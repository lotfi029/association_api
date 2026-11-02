using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Returns;

/// <summary>FR-RET-001 (D-INV-003d). Exactly one of <see cref="FamilyId"/>/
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
        FamilyId = beneficiaryId;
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
    public Guid? FamilyId { get; private set; }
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

    public static Result<StockReturn> Create(
        string returnNumber, ReturnDirection direction, Guid? beneficiaryId, Guid? supplierId, Guid warehouseId,
        DateOnly returnDate, string reason, Guid performedByEmployeeId, Guid? sourceDistributionId, string? notes)
    {
        if (DomainErrors.Blank(returnNumber))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        if (warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (performedByEmployeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        bool directionMatchesParty = direction switch
        {
            ReturnDirection.FromBeneficiary => beneficiaryId is { } b && b != Guid.Empty && supplierId is null,
            ReturnDirection.ToSupplier => supplierId is { } s && s != Guid.Empty && beneficiaryId is null,
            _ => false,
        };

        if (!directionMatchesParty)
        {
            return DomainErrors.ValueInvalid;
        }

        return new StockReturn(returnNumber, direction, beneficiaryId, supplierId, warehouseId, returnDate, reason, performedByEmployeeId, sourceDistributionId, notes);
    }

    /// <summary>FR-RET-003: confirmation is otherwise identical in shape to a receipt or
    /// distribution confirmation.</summary>
    public Result Confirm(Guid confirmedByEmployeeId)
    {
        if (confirmedByEmployeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        Status = ReturnStatus.Confirmed;
        ConfirmedByEmployeeId = confirmedByEmployeeId;

        return Result.Success();
    }

    /// <summary>Mandatory reason, matching Receipt's own cancel shape (N6) - Returns' own FR text
    /// names no cancellation detail of its own beyond the <c>Inventory.Returns.Cancel</c>
    /// permission and the <c>StockReturnCancelled</c> audit event, so this follows the module's
    /// established every-other-confirmable-document convention rather than inventing a
    /// reason-less shape.</summary>
    public Result Cancel(Guid cancelledByEmployeeId, string reason)
    {
        if (cancelledByEmployeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Status = ReturnStatus.Cancelled;
        CancelledByEmployeeId = cancelledByEmployeeId;
        CancelReason = reason;

        return Result.Success();
    }
    /// <summary>INV-FIX-1/H9. Called by every add/update/remove of a Draft line - bumps this
    /// header's own xmin (via SharedKernel.Entity.Touch) with no other state change, so a
    /// document-level action (Confirm, Cancel, Dispatch, Receive) that races a line edit sees a
    /// concurrency conflict instead of silently acting on a document whose lines just
    /// changed.</summary>
    public void MarkLinesChanged() => Touch();
}
