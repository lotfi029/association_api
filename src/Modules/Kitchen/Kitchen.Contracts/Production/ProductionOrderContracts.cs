using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Production;

public sealed record ProductionOrderLineDetail(Guid Id, Guid ProductId, decimal PlannedQty, decimal ActualQty);

public sealed record ProductionOrderSummary(Guid Id, string Number, Guid KitchenId, Guid MealId, int Servings, DateOnly? ProductionDate, string Status);

/// <summary><see cref="MealBatchId"/> is KFIX-1/F2 - additive, appended last. Null for an order
/// that hasn't been Produced yet; at most one batch per order (K1's own unique
/// <c>MealBatches.ProductionOrderId</c>).</summary>
public sealed record ProductionOrderDetail(
    Guid Id, string Number, Guid KitchenId, Guid MealId, Guid? PlanLineId, int Servings, DateOnly? ProductionDate, string Status,
    decimal TotalCost, decimal ValuedQty, decimal UnvaluedQty, IReadOnlyList<ProductionOrderLineDetail> Lines, Guid? MealBatchId);

public sealed record GetProductionOrdersQuery(Guid? KitchenId, string? Status) : IQuery<IReadOnlyList<ProductionOrderSummary>>;

public sealed record GetProductionOrderQuery(Guid Id) : IQuery<ProductionOrderDetail>;

/// <summary>No date field (R3, K0's own plan text: "the create command has no date") - the server
/// sets <c>ProductionDate</c> only at Produce, from <c>OrganizationCalendar.Today</c>.</summary>
public sealed record CreateProductionOrderCommand(Guid KitchenId, Guid MealId, int Servings) : ICommand<Guid>;

public sealed record UpdateProductionOrderLineQuantityCommand(Guid LineId, decimal ActualQty) : ICommand;

public sealed record CancelProductionOrderCommand(Guid Id) : ICommand;

public sealed record ProduceProductionOrderCommand(Guid Id) : ICommand;
