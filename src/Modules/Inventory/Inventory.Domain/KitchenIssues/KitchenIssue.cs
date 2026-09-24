using Inventory.Domain.Enums;
using SharedKernel;

namespace Inventory.Domain.KitchenIssues;

/// <summary>Kitchen K1/K5 (D-KIT-10). A new Inventory document - issuing raw materials to a
/// kitchen is not a warehouse transfer (the destination isn't a warehouse). <see cref="KitchenId"/>
/// and <see cref="RequestId"/> are bare <c>Guid</c>s into Kitchen's own <c>kit</c> schema, no
/// navigation - mirroring FR-INT-INV-001's own no-cross-schema-FK rule, now exercised in the
/// direction Inventory -&gt; Kitchen instead of Inventory -&gt; Hr. <see cref="RequestId"/> is
/// optional (plan D-KIT-10): an urgent issue with no request is allowed.</summary>
internal sealed class KitchenIssue : Entity, IAuditable
{
    private KitchenIssue()
    {
    }

    private KitchenIssue(string number, Guid warehouseId, Guid kitchenId, Guid? requestId, Guid issuedByEmployeeId)
    {
        Number = number;
        WarehouseId = warehouseId;
        KitchenId = kitchenId;
        RequestId = requestId;
        Status = KitchenIssueStatus.Draft;
        IssuedByEmployeeId = issuedByEmployeeId;
    }

    public string Number { get; private set; } = null!;
    public Guid WarehouseId { get; private set; }
    public Guid KitchenId { get; private set; }
    public Guid? RequestId { get; private set; }
    public KitchenIssueStatus Status { get; private set; }
    public Guid IssuedByEmployeeId { get; private set; }
    public string? CancelReason { get; private set; }

    public static KitchenIssue Create(string number, Guid warehouseId, Guid kitchenId, Guid? requestId, Guid issuedByEmployeeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (kitchenId == Guid.Empty)
        {
            throw new ArgumentException("Kitchen id is required.", nameof(kitchenId));
        }

        if (issuedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Issued-by employee id is required.", nameof(issuedByEmployeeId));
        }

        return new KitchenIssue(number, warehouseId, kitchenId, requestId, issuedByEmployeeId);
    }

    public void Confirm() => Status = KitchenIssueStatus.Confirmed;

    public void Cancel(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Status = KitchenIssueStatus.Cancelled;
        CancelReason = reason;
    }

    /// <summary>INV-FIX-1/H9's own header-touch mechanism, ported: bumps this header's own xmin
    /// so a Confirm racing a line add sees a concurrency conflict.</summary>
    public void MarkLinesChanged() => Touch();
}
