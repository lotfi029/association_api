using BuildingBlocks.Events;

namespace Kitchen.Contracts.Events;

/// <summary>K5. Raised by Inventory's own <c>ConfirmKitchenIssueHandler</c>, consumed by this
/// module's <c>MaterialsIssuedToKitchenHandler</c> - the first real cross-module integration event
/// in this codebase (K0's own research pass found zero existing <c>IIntegrationEventHandler</c>
/// implementations anywhere before this). Declared here, in the CONSUMING module's own Contracts
/// project, rather than <c>Inventory.Contracts</c> - <c>Inventory.Application</c> already carries a
/// <c>ProjectReference</c> to <c>Kitchen.Contracts</c> (K4, for <c>IKitchenDirectory</c>/
/// <c>IKitchenRequestReader</c>), so no new coupling is introduced by publishing through it too, and
/// this module owns the shape of what flows into its own domain. IDs and primitives only in the
/// payload (the architectural rule) - <see cref="MaterialsIssuedToKitchenLine.BatchNumber"/>/
/// <see cref="MaterialsIssuedToKitchenLine.ExpiryDate"/>/<see cref="MaterialsIssuedToKitchenLine.UnitValue"/>
/// are primitives copied from Inventory's own <c>ProductBatch</c> at confirm time - Kitchen has no
/// access to that table across the module boundary, so the event carries what the delivery line
/// needs to display, not a batch reference it could dereference later.
/// <para>
/// <b>Once shipped, never rename this type, move its namespace/assembly, or remove a property</b> -
/// <c>OutboxProcessor</c> stores the event's own <c>Type.AssemblyQualifiedName</c> and resolves it
/// with <c>Type.GetType(...)</c> outside any per-message try/catch (head-of-line blocking - K0's
/// own research finding, CLAUDE.md). Only adding a nullable property is safe.
/// </para>
/// <para>REVIEW-2026-12 (L1): nothing publishes or handles it any more (INV3/KV2); kept compiled for old outbox rows.</para>
/// </summary>
[Obsolete("REVIEW-2026-12 (L1): no sender or handler since INV3/KV2; kept only so old outbox rows still resolve (K0).")]
public sealed record MaterialsIssuedToKitchen(
    Guid EventId, DateTimeOffset OccurredAtUtc,
    Guid IssueId, string IssueNumber, Guid KitchenId, Guid WarehouseId, Guid? RequestId,
    IReadOnlyList<MaterialsIssuedToKitchenLine> Lines) : IIntegrationEvent;

public sealed record MaterialsIssuedToKitchenLine(
    Guid ProductId, Guid BatchId, string? BatchNumber, DateOnly? ExpiryDate, decimal? UnitValue, decimal Quantity);

/// <summary>K6b. Raised by Kitchen's own <c>ConfirmKitchenMaterialReturnHandler</c>, consumed by
/// Inventory's <c>MaterialsReturnedFromKitchenHandler</c> - the second cross-module integration
/// event, symmetric with <see cref="MaterialsIssuedToKitchen"/> but flowing the other direction.
/// Declared in Kitchen's own Contracts here too, matching that event's own reasoning even though
/// this one is CONSUMED by Inventory - `Inventory.Application` already references
/// `Kitchen.Contracts`, so there is nowhere better to put a type both sides must agree on that
/// avoids a NEW reference in either direction. IDs and primitives only; never rename, move, or
/// remove a property once shipped (R10). REVIEW-2026-12 (L1): nothing publishes or handles it any more.</summary>
[Obsolete("REVIEW-2026-12 (L1): no sender or handler since INV3/KV2; kept only so old outbox rows still resolve (K0).")]
public sealed record MaterialsReturnedFromKitchen(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReturnId, string ReturnNumber, Guid KitchenId,
    IReadOnlyList<MaterialsReturnedFromKitchenLine> Lines) : IIntegrationEvent;

public sealed record MaterialsReturnedFromKitchenLine(Guid WarehouseId, Guid ProductId, Guid BatchId, decimal Quantity);

/// <summary>KS-A2 (P10/P13): the kitchen asks Inventory for a Draft purchase order for the missing
/// quantities. <see cref="PurchaseOrderId"/> is pre-assigned by the kitchen (stored on its orders and
/// plan before the PO exists); Inventory creates the PO with exactly that id, idempotently.
/// Production without kitchens: <see cref="KitchenId"/> is always <c>Guid.Empty</c>; <see cref="StoreWarehouseId"/> is the PO's
/// destination (a warehouse, or the kitchen store); <see cref="FundId"/> is no longer sent or read. <see cref="Source"/> is <c>KitchenMealCheck</c>, <c>KitchenPlanRelease</c> or (KX) <c>KitchenExtra</c>. Never rename or move
/// this type (the outbox stores its assembly-qualified name - K0).
/// <para>REVIEW-2026-12 (L1): <see cref="KitchenId"/>, <see cref="ProductionOrderId"/>, <see cref="PlanId"/>, <see cref="MealId"/>,
/// <see cref="Servings"/> and <see cref="SeasonId"/> are left over from kitchens, plans and seasons - Inventory reads none of them.
/// They stay (never shrink an event); a sender may pass null / <c>Guid.Empty</c>.</para></summary>
public sealed record KitchenPurchaseRequested(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid PurchaseOrderId, Guid KitchenId, Guid StoreWarehouseId, string Source,
    Guid? ProductionOrderId, Guid? PlanId, Guid? MealId, int? Servings, IReadOnlyList<KitchenPurchaseRequestedLine> Lines,
    Guid? ProductionLineId = null, string? ProductionLineNumber = null, Guid? SeasonId = null, DateOnly? RequestedDeliveryDate = null,
    Guid? ProductionRequestId = null, string? ProductionRequestNumber = null, Guid? SupplierId = null, bool? AppendToExisting = null,
    Guid? RequestedByEmployeeId = null, Guid? FundId = null, string? Notes = null, bool? SendForApproval = null) : IIntegrationEvent;

/// <summary>KV2-K6 adds the nullable estimate (never remove a property, K0).</summary>
public sealed record KitchenPurchaseRequestedLine(Guid ProductId, decimal Quantity, decimal? EstimatedUnitCost = null);

/// <summary>SE-A1 (N8): a season was closed and its kitchen deactivated - Inventory deactivates the
/// kitchen's store(s). Never rename or move this type (the outbox stores its assembly-qualified name).
/// REVIEW-2026-12 (L1): no sender and no handler since PNK.</summary>
[Obsolete("REVIEW-2026-12 (L1): kitchens and seasons are gone (PNK); nothing publishes it. Kept for old outbox rows (K0).")]
public sealed record KitchenSeasonClosed(Guid EventId, DateTimeOffset OccurredAtUtc, Guid KitchenId, Guid SeasonId) : IIntegrationEvent;

/// <summary>SE-A1 (N6): a season was activated (the kitchen reactivated if it was inactive) - Inventory
/// reactivates the kitchen's store(s). Never rename or move this type. REVIEW-2026-12 (L1): no sender and no handler since PNK.</summary>
[Obsolete("REVIEW-2026-12 (L1): kitchens and seasons are gone (PNK); nothing publishes it. Kept for old outbox rows (K0).")]
public sealed record KitchenSeasonActivated(Guid EventId, DateTimeOffset OccurredAtUtc, Guid KitchenId, Guid SeasonId) : IIntegrationEvent;

/// <summary>REVIEW-2026-12 (H2): Inventory could not put some of a <see cref="KitchenPurchaseRequested"/>'s lines on a purchase
/// order - the item is missing or inactive (<see cref="KitchenPurchaseNotOrderedReasons.ItemInactive"/>), or the lines were to be
/// added to an order that is no longer a Draft of that warehouse (<see cref="KitchenPurchaseNotOrderedReasons.OrderNotDraft"/>).
/// The kitchen marks those quantities "not ordered" on its material request rows, so they stop counting as on their way and the
/// line can be bought for again. Declared by the consumer; never rename, move or shrink (K0).</summary>
public sealed record KitchenPurchaseLinesNotOrdered(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid PurchaseOrderId, IReadOnlyList<KitchenPurchaseLineNotOrdered> Lines) : IIntegrationEvent;

public sealed record KitchenPurchaseLineNotOrdered(Guid ProductId, decimal Quantity, string Reason);

public static class KitchenPurchaseNotOrderedReasons
{
    public const string ItemInactive = "ItemInactive";
    public const string OrderNotDraft = "OrderNotDraft";
}
