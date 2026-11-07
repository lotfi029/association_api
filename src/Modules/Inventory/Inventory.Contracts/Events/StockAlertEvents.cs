using BuildingBlocks.Events;

namespace Inventory.Contracts.Events;

/// <summary>Raised by <c>LowStockJob</c>/<c>ExpiryAlertJob</c> (N9) - like every other integration
/// event in this module, zero consumers exist (no notification module, plan §5's own "dropped,
/// recorded, not faked" for `WarehouseKeeperOf`); `OutboxProcessor` treats that as a successful
/// no-op by design (H16's own precedent). IDs and primitives only in the payload (FR-INT-INV-002).</summary>
public sealed record StockBelowMinimum(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ProductId, Guid WarehouseId, decimal Quantity, decimal MinimumQuantity) : IIntegrationEvent;

public sealed record StockExpiringSoon(Guid EventId, DateTimeOffset OccurredAtUtc, Guid BatchId, Guid ProductId, DateOnly ExpiryDate) : IIntegrationEvent;

/// <summary>INV-FIX-3/B6/D3. Enqueued by the stock entry submit (INV2: Donation/Purchase receipts; was <c>ConfirmStockReceiptHandler</c>) once per confirmed
/// receipt (not once per line - N6's own recorded gap, closed here). Owner decision D3: of the 42
/// events the original plan named, only this one and <see cref="DistributionEntitlementOverridden"/>
/// are implemented; the other 40 are recorded as deferred in <c>PROGRESS.md</c>'s decision ledger,
/// named against the WBF source file each would have come from - building a consumer-less event
/// on spec alone, rather than against a real subscriber, is exactly what N7's own
/// <c>LeaveBalanceRecalculated</c> precedent already argued against.</summary>
public sealed record StockReceived(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReceiptId, Guid WarehouseId, Guid SupplierId, Guid ContributionKindId) : IIntegrationEvent;

/// <summary>INV-FIX-3/B6/D3. BS-A1: never enqueued any more - the Needs feature (and its entitlement
/// guard) is gone. Kept compiled, unchanged, so outbox/inbox rows already stored still deserialize
/// (the outbox stores the assembly-qualified name, K0). Never rename, move or shrink it.</summary>
[Obsolete("BS-A1: the Needs feature is removed; never enqueued. Kept so stored outbox rows still deserialize.")]
public sealed record DistributionEntitlementOverridden(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid DistributionId, Guid BeneficiaryId, Guid NeedId,
    decimal RequestedQuantity, decimal RemainingQuantity, Guid OverriddenByEmployeeId) : IIntegrationEvent;

/// <summary>KS-A2 (P9): a receipt linked to a purchase order was confirmed - IDs and primitives only.
/// <see cref="KitchenId"/> is the kitchen of a kitchen store (or the kitchen that raised the PO);
/// <see cref="IsFullyReceived"/> is true once every PO line has received at least its quantity, or when the PO was
/// closed short (FIX-1 A1, <see cref="ClosedShort"/> = true; the top-up is raised for what arrived). A cancelled linked
/// receipt publishes it with <see cref="IsFullyReceived"/> = false (FIX-1 C4, the kitchen only refreshes). Never
/// rename or move this type (the outbox stores its assembly-qualified name - K0).</summary>
public sealed record PurchaseOrderReceived(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid PurchaseOrderId, Guid WarehouseId, Guid? KitchenId, Guid? SourceProductionOrderId,
    bool IsFullyReceived, bool? ClosedShort = null) : IIntegrationEvent;

/// <summary>FIX-1 (A2): a purchase order for a kitchen (a kitchen store, or raised by the kitchen) was cancelled -
/// the kitchen puts the orders that waited on it back to AwaitingMaterials. Only published when
/// <see cref="KitchenId"/> is known. Never rename or move this type (K0).</summary>
public sealed record PurchaseOrderCancelled(Guid EventId, DateTimeOffset OccurredAtUtc, Guid PurchaseOrderId, Guid WarehouseId, Guid? KitchenId)
    : IIntegrationEvent;
