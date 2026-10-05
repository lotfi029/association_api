using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Planning;

/// <summary>KW-A (K8): <see cref="OrderId"/>/<see cref="OrderNumber"/>/<see cref="OrderStatus"/> are the
/// line's live (non-Cancelled) production order, appended - null while the line has none. They stand
/// in for the plan's "outputs" read.</summary>
public sealed record ProductionPlanLineDetail(
    Guid Id, Guid MealId, int PlannedServings, Guid? OrderId = null, string? OrderNumber = null, string? OrderStatus = null);

public sealed record ProductionPlanSummary(Guid Id, string Number, Guid KitchenId, DateOnly PlanDate, string Status);

/// <summary>FIX-1 (A5/D1, rev R3): <see cref="CanClose"/> = Approved, at least one order, and no open order - after a
/// Cancel the plan no longer closes itself; the user closes it (or releases the cancelled line again).</summary>
public sealed record ProductionPlanDetail(
    Guid Id, string Number, Guid KitchenId, DateOnly PlanDate, string Status, IReadOnlyList<ProductionPlanLineDetail> Lines, bool CanClose = false);

/// <summary>D-KIT-14's own ceil rule, summed across every plan line that shares this ingredient
/// product. <see cref="AvailableQty"/> excludes a <c>KitchenStock</c> lot already expired as of the
/// plan's own <c>PlanDate</c> - an expired lot counts as unavailable.</summary>
public sealed record ProductionPlanRequirementItem(Guid ProductId, decimal RequiredQty, decimal AvailableQty, decimal ShortfallQty);

public sealed record GetProductionPlansQuery(Guid? KitchenId, string? Status, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<ProductionPlanSummary>>;

public sealed record GetProductionPlanQuery(Guid Id) : IQuery<ProductionPlanDetail>;

/// <summary>D-KIT-21: requirements can be viewed in any plan status.</summary>
public sealed record GetProductionPlanRequirementsQuery(Guid PlanId) : IQuery<IReadOnlyList<ProductionPlanRequirementItem>>;

public sealed record CreateProductionPlanCommand(Guid KitchenId, DateOnly PlanDate) : ICommand<Guid>;

public sealed record UpdateProductionPlanHeaderCommand(Guid Id, DateOnly PlanDate) : ICommand;

public sealed record AddProductionPlanLineCommand(Guid PlanId, Guid MealId, int PlannedServings) : ICommand<Guid>;

public sealed record RemoveProductionPlanLineCommand(Guid Id) : ICommand;

public sealed record ApproveProductionPlanCommand(Guid Id) : ICommand;

/// <summary>FIX-1 (A5/D1, rev R3): Approved-only (with open orders it behaves as before). Also cancels the plan's still-open
/// Draft/Submitted material requests; the plan's open purchase orders are listed, not cancelled (another module - the
/// season close check still catches them).</summary>
public sealed record CloseProductionPlanCommand(Guid Id) : ICommand<ClosePlanResult>;

public sealed record ClosePlanResult(IReadOnlyList<Guid> CancelledRequestIds, IReadOnlyList<Guid> OpenPurchaseOrderIds);

/// <summary>D-KIT-21: Approved-only. Creates one Draft <c>MaterialRequest</c> (`SourcePlanId` set)
/// with one line per ingredient product whose shortfall is positive.</summary>
public sealed record GenerateShortageRequestCommand(Guid PlanId) : ICommand<Guid>;

/// <summary>D-KIT-21/R4: Approved-only. Creates a Draft <c>ProductionOrder</c> for each plan line
/// that has no live (non-Cancelled) order yet.</summary>
public sealed record GenerateProductionOrdersCommand(Guid PlanId) : ICommand<IReadOnlyList<Guid>>;

/// <summary>KW-A (K4/K6): the orders released (or re-requested) and the material request they wait
/// on - null when no request was needed.</summary>
/// <summary>KS-A2 (P13): <see cref="PurchaseOrderId"/> is set (and no request) when something was missing even from the kitchen's store - the orders wait for the purchase.</summary>
public sealed record ReleasePlanResult(IReadOnlyList<Guid> OrderIds, Guid? MaterialRequestId, string? MaterialRequestNumber, Guid? PurchaseOrderId = null);

/// <summary>KW-A (K4): approve a Draft plan if needed, create the orders for lines without a live
/// order (and adopt the plan's old Draft orders, R3), submit the shortfall request, and move the
/// orders to AwaitingMaterials - or Ready when the kitchen already holds everything.</summary>
public sealed record ReleaseProductionPlanCommand(Guid PlanId, Guid? StoreWarehouseId = null) : ICommand<ReleasePlanResult>;
