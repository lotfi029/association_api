using Kitchen.Domain.Enums;
using SharedKernel;

namespace Kitchen.Domain.WriteOffs;

/// <summary>Plan §1. Draft then Confirm (K6) - nothing to reverse once waste is Confirmed
/// (matches <c>Inventory.Domain.Adjustments.StockAdjustment</c>'s own shape). KFIX-1/F12 added a
/// Draft-only <see cref="Cancel"/> for discarding a draft that was never confirmed.</summary>
internal sealed class MaterialWriteOff : Entity, IAuditable
{
    private MaterialWriteOff()
    {
    }

    private MaterialWriteOff(string number, Guid kitchenId, MaterialWriteOffReason reason)
    {
        Number = number;
        KitchenId = kitchenId;
        Reason = reason;
        Status = DocumentStatus.Draft;
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }
    public MaterialWriteOffReason Reason { get; private set; }
    public DocumentStatus Status { get; private set; }
    public Guid? ConfirmedByEmployeeId { get; private set; }

    public static MaterialWriteOff Create(string number, Guid kitchenId, MaterialWriteOffReason reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);

        if (kitchenId == Guid.Empty)
        {
            throw new ArgumentException("Kitchen id is required.", nameof(kitchenId));
        }

        return new MaterialWriteOff(number, kitchenId, reason);
    }

    public void Confirm(Guid confirmedByEmployeeId)
    {
        if (confirmedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Confirmed-by employee id is required.", nameof(confirmedByEmployeeId));
        }

        Status = DocumentStatus.Confirmed;
        ConfirmedByEmployeeId = confirmedByEmployeeId;
    }

    /// <summary>KFIX-1/F12. The handler enforces the Draft-only guard externally, matching
    /// <see cref="Confirm"/>'s own guard style - this setter carries no invariant of its own.</summary>
    public void Cancel() => Status = DocumentStatus.Cancelled;

    public void MarkLinesChanged() => Touch();
}
