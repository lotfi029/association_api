using Inventory.Domain.Enums;
using SharedKernel;

namespace Inventory.Domain.KitchenIssues;

/// <summary>K6b (D-KIT-17/18). Created by Inventory's own
/// <c>MaterialsReturnedFromKitchenHandler</c> - one per warehouse a kitchen's return touches.
/// <see cref="SourceReturnId"/>+<see cref="WarehouseId"/> is unique - the idempotency backstop for
/// a possible re-delivery of the same event, alongside the shared inbox's own dedupe.
/// <see cref="KitchenId"/> is a bare <c>Guid</c> into Kitchen's own schema.</summary>
internal sealed class KitchenReturnReceipt : Entity, IAuditable
{
    private KitchenReturnReceipt()
    {
    }

    private KitchenReturnReceipt(string number, Guid warehouseId, Guid kitchenId, Guid sourceReturnId, string sourceReturnNumber)
    {
        Number = number;
        WarehouseId = warehouseId;
        KitchenId = kitchenId;
        SourceReturnId = sourceReturnId;
        SourceReturnNumber = sourceReturnNumber;
        Status = KitchenReturnReceiptStatus.Pending;
    }

    public string Number { get; private set; } = null!;
    public Guid WarehouseId { get; private set; }
    public Guid KitchenId { get; private set; }
    public Guid SourceReturnId { get; private set; }
    public string SourceReturnNumber { get; private set; } = null!;
    public KitchenReturnReceiptStatus Status { get; private set; }
    public string? DiscrepancyReason { get; private set; }

    public static KitchenReturnReceipt Create(string number, Guid warehouseId, Guid kitchenId, Guid sourceReturnId, string sourceReturnNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceReturnNumber);

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (kitchenId == Guid.Empty)
        {
            throw new ArgumentException("Kitchen id is required.", nameof(kitchenId));
        }

        if (sourceReturnId == Guid.Empty)
        {
            throw new ArgumentException("Source return id is required.", nameof(sourceReturnId));
        }

        return new KitchenReturnReceipt(number, warehouseId, kitchenId, sourceReturnId, sourceReturnNumber);
    }

    /// <summary>K6b: any line's shortfall (<c>ReceivedQty &lt; ReturnedQty</c>) requires
    /// <paramref name="discrepancyReason"/> non-null - the handler enforces this before
    /// calling.</summary>
    public void Receive(string? discrepancyReason)
    {
        Status = KitchenReturnReceiptStatus.Received;
        DiscrepancyReason = discrepancyReason;
    }
}
