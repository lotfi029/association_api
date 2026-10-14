using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Production;

/// <summary>KX (FR-017.9): <see cref="IsExtra"/>/<see cref="ExtraId"/>/<see cref="ChargeToOverhead"/> appended - an approved
/// extra's own line («إضافي»), never from the recipe.</summary>
public sealed record ProductionOrderLineDetail(
    Guid Id, Guid ProductId, decimal PlannedQty, decimal ActualQty, bool IsExtra = false, Guid? ExtraId = null, bool ChargeToOverhead = false);

/// <summary>SE-A2 (F2): one material request an order is linked to. <see cref="Purpose"/> is Manual | Initial |
/// TopUp | ReRequest; <see cref="IsActive"/> is false for a link superseded by a re-request.</summary>
public sealed record LinkedRequestItem(Guid Id, string Number, string Purpose, string Status, bool IsActive);

/// <summary>KW-A (K8): <see cref="MaterialRequestId"/>/<see cref="MaterialRequestNumber"/> appended. SE-A2: they
/// now name the order's latest ACTIVE linked request (an order can wait on several - see the detail's
/// <c>Requests</c>).</summary>
public sealed record ProductionOrderSummary(
    Guid Id, string Number, Guid KitchenId, Guid MealId, int Servings, DateOnly? ProductionDate, string Status,
    Guid? MaterialRequestId = null, string? MaterialRequestNumber = null,
    Guid? SponsorSupplierId = null, string? SponsorNameAr = null, Guid? PurchaseOrderId = null, string? PurchaseOrderNumber = null);

/// <summary><see cref="MealBatchId"/> is KFIX-1/F2 - additive, appended last. Null for an order
/// that hasn't been Produced yet; at most one batch per order (K1's own unique
/// <c>MealBatches.ProductionOrderId</c>).</summary>
public sealed record ProductionOrderDetail(
    Guid Id, string Number, Guid KitchenId, Guid MealId, Guid? PlanLineId, int Servings, DateOnly? ProductionDate, string Status,
    decimal? TotalCost, decimal ValuedQty, decimal UnvaluedQty, IReadOnlyList<ProductionOrderLineDetail> Lines, Guid? MealBatchId,
    Guid? MaterialRequestId = null, string? MaterialRequestNumber = null,
    Guid? SponsorSupplierId = null, string? SponsorNameAr = null, Guid? PurchaseOrderId = null, string? PurchaseOrderNumber = null,
    IReadOnlyList<LinkedRequestItem>? Requests = null);

public sealed record GetProductionOrdersQuery(Guid? KitchenId, string? Status, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<ProductionOrderSummary>>;

public sealed record GetProductionOrderQuery(Guid Id) : IQuery<ProductionOrderDetail>;

/// <summary>No date field (R3, K0's own plan text: "the create command has no date") - the server
/// sets <c>ProductionDate</c> only at Produce, from <c>OrganizationCalendar.Today</c>.</summary>
public sealed record CreateProductionOrderCommand(Guid KitchenId, Guid MealId, int Servings, Guid? SponsorSupplierId = null) : ICommand<Guid>;

/// <summary>KS-A2 (P2): override an open order's sponsor (null clears it).</summary>
public sealed record SetProductionOrderSponsorCommand(Guid Id, Guid? SponsorSupplierId) : ICommand;

/// <summary>KS-A2 (P14): AwaitingPurchase only - request the materials once the purchase is in.</summary>
public sealed record RequestProductionMaterialsCommand(Guid Id) : ICommand<Planning.ReleasePlanResult>;

public sealed record UpdateProductionOrderLineQuantityCommand(Guid LineId, decimal ActualQty) : ICommand;

public sealed record CancelProductionOrderCommand(Guid Id) : ICommand;

public sealed record ProduceProductionOrderCommand(Guid Id) : ICommand;

/// <summary>KW-A (K6, R2): exactly one of <see cref="MaterialRequestId"/> (a Rejected request's
/// MaterialsRejected orders) or <see cref="PlanId"/> (the plan's MaterialsRejected orders plus its
/// AwaitingMaterials orders with no request).</summary>
public sealed record ReRequestMaterialsCommand(Guid? MaterialRequestId, Guid? PlanId) : ICommand<Planning.ReleasePlanResult>;
