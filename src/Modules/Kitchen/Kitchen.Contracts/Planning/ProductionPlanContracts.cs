using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Planning;

public sealed record ProductionPlanLineDetail(Guid Id, Guid MealId, int PlannedServings);

public sealed record ProductionPlanSummary(Guid Id, string Number, Guid KitchenId, DateOnly PlanDate, string Status);

public sealed record ProductionPlanDetail(
    Guid Id, string Number, Guid KitchenId, DateOnly PlanDate, string Status, IReadOnlyList<ProductionPlanLineDetail> Lines);

/// <summary>D-KIT-14's own ceil rule, summed across every plan line that shares this ingredient
/// product. <see cref="AvailableQty"/> excludes a <c>KitchenStock</c> lot already expired as of the
/// plan's own <c>PlanDate</c> - an expired lot counts as unavailable.</summary>
public sealed record ProductionPlanRequirementItem(Guid ProductId, decimal RequiredQty, decimal AvailableQty, decimal ShortfallQty);

public sealed record GetProductionPlansQuery(Guid? KitchenId, string? Status) : IQuery<IReadOnlyList<ProductionPlanSummary>>;

public sealed record GetProductionPlanQuery(Guid Id) : IQuery<ProductionPlanDetail>;

/// <summary>D-KIT-21: requirements can be viewed in any plan status.</summary>
public sealed record GetProductionPlanRequirementsQuery(Guid PlanId) : IQuery<IReadOnlyList<ProductionPlanRequirementItem>>;

public sealed record CreateProductionPlanCommand(Guid KitchenId, DateOnly PlanDate) : ICommand<Guid>;

public sealed record UpdateProductionPlanHeaderCommand(Guid Id, DateOnly PlanDate) : ICommand;

public sealed record AddProductionPlanLineCommand(Guid PlanId, Guid MealId, int PlannedServings) : ICommand<Guid>;

public sealed record RemoveProductionPlanLineCommand(Guid Id) : ICommand;

public sealed record ApproveProductionPlanCommand(Guid Id) : ICommand;

public sealed record CloseProductionPlanCommand(Guid Id) : ICommand;

/// <summary>D-KIT-21: Approved-only. Creates one Draft <c>MaterialRequest</c> (`SourcePlanId` set)
/// with one line per ingredient product whose shortfall is positive.</summary>
public sealed record GenerateShortageRequestCommand(Guid PlanId) : ICommand<Guid>;

/// <summary>D-KIT-21/R4: Approved-only. Creates a Draft <c>ProductionOrder</c> for each plan line
/// that has no live (non-Cancelled) order yet.</summary>
public sealed record GenerateProductionOrdersCommand(Guid PlanId) : ICommand<IReadOnlyList<Guid>>;
