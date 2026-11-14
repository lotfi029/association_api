using BuildingBlocks.Events;

namespace Inventory.Contracts.Events;

/// <summary>Raised by <c>LowStockJob</c> (N9; INV3: per item and warehouse from <c>ItemReorderLevels</c> - the plan's "LowStockDetected", never renamed, K0) - like every other integration
/// event in this module, zero consumers exist (no notification module, plan §5's own "dropped,
/// recorded, not faked" for `WarehouseKeeperOf`); `OutboxProcessor` treats that as a successful
/// no-op by design (H16's own precedent). IDs and primitives only in the payload (FR-INT-INV-002).</summary>
public sealed record StockBelowMinimum(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ProductId, Guid WarehouseId, decimal Quantity, decimal MinimumQuantity) : IIntegrationEvent;

/// <summary>INV3 P5: a Donation purchase receipt was submitted - the donor, the document and its value (Σ line amounts, in
/// the stock unit's money). Enqueued in the submit's own save. No consumer yet (OutboxProcessor treats that as a no-op).</summary>
public sealed record GoodsDonationReceived(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid SupplierId, Guid DocumentId, string DocumentNumber, Guid WarehouseId, decimal Value) : IIntegrationEvent;

/// <summary>INV3 P5: one of the five documents reached Submitted (a two-step transfer when it is received). DocType is the
/// document type's name. Enqueued in the submit's own save. No consumer yet.</summary>
public sealed record StockDocumentSubmitted(Guid EventId, DateTimeOffset OccurredAtUtc, string DocType, Guid DocumentId, string DocumentNumber) : IIntegrationEvent;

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
/// rename or move this type (the outbox stores its assembly-qualified name - K0). KV2-K11: <see cref="SourceProductionOrderId"/> is
/// always null now (kept, never removed - K0); <see cref="KitchenLineId"/> names the kitchen line.</summary>
public sealed record PurchaseOrderReceived(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid PurchaseOrderId, Guid WarehouseId, Guid? KitchenId, Guid? SourceProductionOrderId,
    bool IsFullyReceived, bool? ClosedShort = null, Guid? KitchenLineId = null) : IIntegrationEvent;

/// <summary>FIX-1 (A2): a purchase order for a kitchen (a kitchen store, or raised by the kitchen) was cancelled -
/// the kitchen puts the orders that waited on it back to AwaitingMaterials. Only published when
/// <see cref="KitchenId"/> is known. Never rename or move this type (K0).</summary>
public sealed record PurchaseOrderCancelled(Guid EventId, DateTimeOffset OccurredAtUtc, Guid PurchaseOrderId, Guid WarehouseId, Guid? KitchenId, Guid? KitchenLineId = null)
    : IIntegrationEvent;
