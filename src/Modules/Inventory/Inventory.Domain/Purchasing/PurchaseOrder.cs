using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Purchasing;

/// <summary>
/// KS-A2 (P7): a purchase order - QUANTITIES ONLY, no prices (D4: accounting is deferred). Created by
/// hand, or by the kitchen (<c>KitchenPurchaseRequested</c>, with the Id the kitchen pre-assigned, so
/// the kitchen can store it before the PO exists). <see cref="SupplierId"/> may be empty on a Draft; it
/// is required at <see cref="Send"/>. Receipts linked to a Sent PO count towards its lines; the status
/// follows (PartiallyReceived / Received). A PO with receipts can no longer be cancelled.
/// </summary>
internal sealed class PurchaseOrder : Entity, IAuditable
{
    private PurchaseOrder()
    {
    }

    private PurchaseOrder(
        Guid id, string number, Guid warehouseId, Guid? supplierId, PurchaseOrderSource source, Guid? sourceKitchenId,
        Guid? sourceProductionOrderId, Guid? sourcePlanId, Guid? sourceMealId, int? servings, string? notes, Guid? createdByEmployeeId)
        : base(id)
    {
        Number = number;
        WarehouseId = warehouseId;
        SupplierId = supplierId;
        Status = PurchaseOrderStatus.Draft;
        Source = source;
        SourceKitchenId = sourceKitchenId;
        SourceProductionOrderId = sourceProductionOrderId;
        SourcePlanId = sourcePlanId;
        SourceMealId = sourceMealId;
        Servings = servings;
        Notes = notes;
        CreatedByEmployeeId = createdByEmployeeId;
    }

    public string Number { get; private set; } = null!;
    public Guid WarehouseId { get; private set; }
    public Guid? SupplierId { get; private set; }
    public PurchaseOrderStatus Status { get; private set; }
    public PurchaseOrderSource Source { get; private set; }
    public Guid? SourceKitchenId { get; private set; }
    public Guid? SourceProductionOrderId { get; private set; }
    public Guid? SourcePlanId { get; private set; }
    public Guid? SourceMealId { get; private set; }
    public int? Servings { get; private set; }

    /// <summary>SE-A1 (N4): the kitchen's Active season when the PO is for a kitchen store or raised by a
    /// kitchen (bare Guid into <c>kit.Seasons</c>); null otherwise.</summary>
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid? seasonId) => SeasonId = seasonId;
    public string? Notes { get; private set; }
    public string? CancelReason { get; private set; }

    /// <summary>Null for a PO the system created from a kitchen request (no acting employee).</summary>
    public Guid? CreatedByEmployeeId { get; private set; }

    public DateTime? SentAtUtc { get; private set; }
    public Guid? SentByEmployeeId { get; private set; }

    public bool IsOpen => Status is PurchaseOrderStatus.Draft or PurchaseOrderStatus.Sent or PurchaseOrderStatus.PartiallyReceived;

    public static Result<PurchaseOrder> Create(
        Guid id, string number, Guid warehouseId, Guid? supplierId, PurchaseOrderSource source, Guid? sourceKitchenId,
        Guid? sourceProductionOrderId, Guid? sourcePlanId, Guid? sourceMealId, int? servings, string? notes, Guid? createdByEmployeeId)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new PurchaseOrder(
            id, number, warehouseId, supplierId, source, sourceKitchenId, sourceProductionOrderId, sourcePlanId, sourceMealId, servings, notes, createdByEmployeeId);
    }

    /// <summary>Draft only - the handler checks the status first.</summary>
    public void UpdateHeader(Guid warehouseId, Guid? supplierId, string? notes)
    {
        WarehouseId = warehouseId;
        SupplierId = supplierId;
        Notes = notes;
    }

    public void Send(Guid employeeId, DateTime nowUtc)
    {
        Status = PurchaseOrderStatus.Sent;
        SentByEmployeeId = employeeId;
        SentAtUtc = nowUtc;
    }

    public Result Cancel(string reason)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Status = PurchaseOrderStatus.Cancelled;
        CancelReason = reason;

        return Result.Success();
    }

    /// <summary>FIX-1 (A1): close a PartiallyReceived PO with what arrived («إغلاق بالكمية المستلمة»). The lines keep
    /// their received quantity; the status is final (a later receipt cancel is refused, R1).</summary>
    public Result CloseShort(string? reason)
    {
        if (Status != PurchaseOrderStatus.PartiallyReceived)
        {
            return Result.Failure(Errors.PurchaseOrderErrors.NotPartiallyReceived);
        }

        Status = PurchaseOrderStatus.ClosedShort;
        CancelReason = string.IsNullOrWhiteSpace(reason) ? CancelReason : reason.Trim();
        return Result.Success();
    }

    /// <summary>P9: after a linked receipt is confirmed (or cancelled), the status follows the lines -
    /// Received once every line has received at least its quantity, PartiallyReceived when anything
    /// has been received, otherwise back to Sent.</summary>
    public void RecomputeReceiptStatus(IReadOnlyCollection<PurchaseOrderLine> lines)
    {
        if (Status == PurchaseOrderStatus.ClosedShort)
        {
            return; // FIX-1 (A1): final - the lines keep counting, the status does not move.
        }

        bool all = lines.Count > 0 && lines.All(l => l.ReceivedQuantity >= l.Quantity);
        bool any = lines.Any(l => l.ReceivedQuantity > 0);
        Status = all ? PurchaseOrderStatus.Received : any ? PurchaseOrderStatus.PartiallyReceived : PurchaseOrderStatus.Sent;
    }

    public void MarkLinesChanged() => Touch();
}
