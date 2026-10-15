using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Production;

/// <summary>KX (FR-017, plan §3.1): what an extra would do, before it is submitted - no write, no lock. Enum values travel
/// as their names (<c>Charge</c>: Production | KitchenOverhead).</summary>
public sealed record PreviewProductionExtraQuery(Guid ProductionOrderId, Guid ProductId, decimal Quantity, string? Charge, Guid? PlanId = null)
    : IQuery<ProductionExtraPreview>;

public sealed record ExtraMealRef(Guid ProductionOrderId, Guid MealId, string MealNameAr, int Servings);

/// <summary>X-D5: <see cref="FromKitchen"/> + <see cref="FromStore"/> + <see cref="ToPurchase"/> = the quantity.
/// <see cref="PerMealImpact"/> = value ÷ the order's servings (FR-017.2a), 0 when charged to kitchen overhead, null when
/// the value is unknown. <see cref="ApprovalReason"/> is a code: WithinLimit | OverLimit | OverPercent | UnknownValue.
/// <see cref="Warnings"/> are codes: DuplicateExtra | OpenPurchaseOrder | InRecipe | UnknownValue.</summary>
public sealed record ProductionExtraPreview(
    ExtraMealRef Meal, string Kind, string? UnitNameAr, bool AllowsFractions,
    decimal FromKitchen, decimal FromStore, decimal ToPurchase,
    decimal? EstimatedUnitValue, decimal? EstimatedValue, decimal? PerMealImpact,
    bool ApprovalRequired, string ApprovalReason, decimal ApprovalLimit, decimal ApprovalPercent, decimal? PlannedMaterialCost,
    IReadOnlyList<string> Warnings);

/// <summary>KX (plan §3.2): <see cref="ReasonCategory"/> (SponsorTaste | MoreBeneficiaries | RecipeShortfall | Packaging |
/// Other) and <see cref="ReasonText"/> (3-500) are required (FR-017.2b). <see cref="PlanId"/> is sent from the plan page
/// (R6). <see cref="StoreWarehouseId"/> picks the store a purchase is for when the kitchen has several.</summary>
public sealed record CreateProductionExtraCommand(
    Guid ProductionOrderId, Guid ProductId, decimal Quantity, string? ReasonCategory, string? ReasonText, string? Charge,
    Guid? PlanId = null, Guid? StoreWarehouseId = null) : ICommand<ProductionExtraCreated>;

public sealed record ProductionExtraCreated(Guid Id, string Number, string Status);

public sealed record ApproveProductionExtraCommand(Guid Id, string? Note = null, Guid? StoreWarehouseId = null) : ICommand<ProductionExtraCreated>;

public sealed record RejectProductionExtraCommand(Guid Id, string? Note) : ICommand;

public sealed record CancelProductionExtraCommand(Guid Id, string? Reason) : ICommand;

/// <summary>C5/R2: lower an approved extra to <see cref="Quantity"/> (≥ issued + the kitchen part, &lt; current).</summary>
public sealed record ReduceProductionExtraCommand(Guid Id, decimal Quantity, string? Note) : ICommand;

public sealed record ApproveProductionExtraRequest(string? Note, Guid? StoreWarehouseId);

public sealed record RejectProductionExtraRequest(string? Note);

public sealed record CancelProductionExtraRequest(string? Reason);

public sealed record ReduceProductionExtraRequest(decimal Quantity, string? Note);

/// <summary>KX (plan §3.7): the list. <see cref="Status"/> filters one status, or "open" (PendingApproval + Approved, the
/// default), or "all", or "needsAction" (KXF-5: approved, purchase cancelled, not resolved - the badge's count). An approver (<c>Kitchen.Extras.Approve</c>) sees every kitchen (C1).</summary>
public sealed record GetProductionExtrasQuery(
    string? Status, Guid? KitchenId, Guid? PlanId, Guid? ProductionOrderId, Guid? MealId, DateOnly? From, DateOnly? To,
    int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<ProductionExtraSummary>>;

public sealed record ProductionExtraSummary(
    Guid Id, string Number, Guid KitchenId, string KitchenNameAr, Guid? PlanId, Guid ProductionOrderId, string ProductionOrderNumber,
    Guid MealId, string MealNameAr, Guid ProductId, string ProductNameAr, string? UnitNameAr, string Kind, decimal Quantity,
    string ReasonCategory, string ReasonText, string Charge, decimal FromKitchenQty, decimal FromStoreQty, decimal ToPurchaseQty,
    decimal? EstimatedValue, bool ApprovalRequired, string Status, string? SourceStatus, Guid RequestedByEmployeeId,
    DateTime RequestedAtUtc, bool CanApprove, string? RequestedByNameAr = null, DateTime? SourceResolvedAtUtc = null);

public sealed record GetProductionExtraQuery(Guid Id) : IQuery<ProductionExtraDetail>;

public sealed record ProductionExtraHistoryItem(string? FromStatus, string ToStatus, DateTime AtUtc, Guid? EmployeeId, string? EmployeeNameAr, string? Note);

/// <summary>The extra with its links and how far it got: issued on its requests, received on its PO, consumed at produce.
/// <see cref="ReduceMinimum"/> = issued + the kitchen part (R2) - the smallest quantity <c>reduce</c> accepts.
/// <see cref="ReceivedSurplusQty"/> (KXF-1/F10) = what the purchase order received beyond what the extra's purchase-side
/// requests hold (after a reduce, or a receipt after the order closed) - it stays in the store's stock; 0 when nothing.</summary>
public sealed record ProductionExtraDetail(
    ProductionExtraSummary Extra, decimal? EstimatedUnitValue, Guid? DecidedByEmployeeId, string? DecidedByNameAr,
    DateTime? DecidedAtUtc, string? DecisionNote, string? RequestedByNameAr,
    Guid? MaterialRequestId, string? MaterialRequestNumber, string? MaterialRequestStatus,
    Guid? PurchaseOrderId, string? PurchaseOrderNumber, string? PurchaseOrderStatus, Guid? ProductionOrderLineId,
    decimal IssuedQty, decimal ReceivedQty, decimal ConsumedQty, decimal ReduceMinimum,
    IReadOnlyList<ProductionExtraHistoryItem> History, decimal ReceivedSurplusQty);

/// <summary>KX (FR-017.2a): the "meals of the current production" - the open orders of a plan (or the one order).</summary>
public sealed record GetProductionMealsQuery(Guid? PlanId, Guid? ProductionOrderId) : IQuery<IReadOnlyList<ProductionMealItem>>;

public sealed record ProductionMealItem(Guid ProductionOrderId, string OrderNumber, Guid MealId, string MealNameAr, int Servings, string Status);
