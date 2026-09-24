using Kitchen.Domain.Enums;
using SharedKernel;

namespace Kitchen.Domain.WriteOffs;

/// <summary>Plan §1. Draft then Confirm (K6) - no Cancel, matching
/// <c>Inventory.Domain.Adjustments.StockAdjustment</c>'s own shape (there is nothing to reverse
/// once waste is confirmed).</summary>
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

    public void MarkLinesChanged() => Touch();
}
