using Inventory.Domain.Enums;
using SharedKernel;

namespace Inventory.Domain.Adjustments;

/// <summary>FR-ADJ-001..003. <see cref="ReasonText"/> is required when <see cref="Reason"/> is
/// <see cref="AdjustmentReason.Other"/> (N8's own check plus this session's own
/// <c>CK_Adj_OtherText</c>-equivalent constraint). <see cref="CreatedByEmployeeId"/>/
/// <see cref="ConfirmedByEmployeeId"/> are bare <c>Guid</c>s, no navigation to Hr
/// (FR-INT-INV-001).</summary>
internal sealed class StockAdjustment : Entity, IAuditable
{
    private StockAdjustment()
    {
    }

    private StockAdjustment(string adjustmentNumber, Guid warehouseId, DateOnly adjustmentDate, AdjustmentReason reason, string? reasonText, Guid createdByEmployeeId)
    {
        AdjustmentNumber = adjustmentNumber;
        WarehouseId = warehouseId;
        AdjustmentDate = adjustmentDate;
        Status = AdjustmentStatus.Draft;
        Reason = reason;
        ReasonText = reasonText;
        CreatedByEmployeeId = createdByEmployeeId;
    }

    public string AdjustmentNumber { get; private set; } = null!;
    public Guid WarehouseId { get; private set; }
    public DateOnly AdjustmentDate { get; private set; }
    public AdjustmentStatus Status { get; private set; }
    public AdjustmentReason Reason { get; private set; }
    public string? ReasonText { get; private set; }
    public Guid CreatedByEmployeeId { get; private set; }
    public Guid? ConfirmedByEmployeeId { get; private set; }

    public static StockAdjustment Create(string adjustmentNumber, Guid warehouseId, DateOnly adjustmentDate, AdjustmentReason reason, string? reasonText, Guid createdByEmployeeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adjustmentNumber);

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (reason == AdjustmentReason.Other && string.IsNullOrWhiteSpace(reasonText))
        {
            throw new ArgumentException("Reason text is required when the reason is Other.", nameof(reasonText));
        }

        if (createdByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Created-by employee id is required.", nameof(createdByEmployeeId));
        }

        return new StockAdjustment(adjustmentNumber, warehouseId, adjustmentDate, reason, reasonText, createdByEmployeeId);
    }

    /// <summary>FR-ADJ-003. The threshold/self-confirm check is the handler's own job (it needs a
    /// second, tracked read of the adjustment's own lines) - this method only records the
    /// header's side of confirmation.</summary>
    /// <summary>RV3 (INV-F6): discards a Draft (BR-007 - a status, never a delete). No stock moved for a
    /// Draft, so there is nothing to reverse. No reason column exists for adjustments, and RV3 adds no
    /// migration: who and when are in the audit log (<c>StockAdjustment</c> is <c>IAuditable</c>).</summary>
    public void CancelDraft()
    {
        if (Status != AdjustmentStatus.Draft)
        {
            throw new InvalidOperationException("Only a Draft adjustment can be cancelled.");
        }

        Status = AdjustmentStatus.Cancelled;
    }

    public void Confirm(Guid confirmedByEmployeeId)
    {
        if (confirmedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Confirming employee id is required.", nameof(confirmedByEmployeeId));
        }

        Status = AdjustmentStatus.Confirmed;
        ConfirmedByEmployeeId = confirmedByEmployeeId;
    }
    /// <summary>INV-FIX-1/H9. Called by every add/update/remove of a Draft line - bumps this
    /// header's own xmin (via SharedKernel.Entity.Touch) with no other state change, so a
    /// document-level action (Confirm, Cancel, Dispatch, Receive) that races a line edit sees a
    /// concurrency conflict instead of silently acting on a document whose lines just
    /// changed.</summary>
    public void MarkLinesChanged() => Touch();
}
