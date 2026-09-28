using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Costing;

// FIX-5 (KITCHEN-MEAL-COST-PLAN.md §2-§4): the cost of ONE meal (one serving) of a batch (one production order). Quantities
// and unit values are rounded to 4 dp (FIX-6 n3) and money to 2 dp for display only - every per-meal figure divides the
// unrounded values.

/// <summary>One ingredient of the batch: its batch quantity and money, and the same per meal. <see cref="ValueSource"/> is
/// <see cref="IngredientValueSources"/> (a produced line mixing valued and unvalued rows takes the weakest source).</summary>
public sealed record MealCostLine(
    Guid ProductId, string ProductNameAr, string? UnitNameAr, decimal BatchQuantity, decimal QuantityPerMeal,
    decimal? UnitValue, string ValueSource, decimal BatchMoney, decimal MoneyPerMeal);

/// <summary>The batch money a manager set by hand (<c>PUT /api/production-orders/{id}/batch-money</c>).</summary>
public sealed record MealCostOverride(decimal Amount, string Note, Guid? ById, string? ByNameAr, DateTime AtUtc);

/// <summary>
/// <see cref="Basis"/>: <c>Planned</c> (an open or cancelled order - the planned servings and the order's lines valued through
/// <see cref="IIngredientValueSource"/>) or <c>Produced</c> (the produced servings and the actual consumption, unvalued rows
/// at the estimate frozen at produce). <see cref="EstimatesLive"/>: a produced order from before FIX-2 has no frozen
/// estimates, so its unvalued rows use today's E4 estimate. <see cref="BatchMoney"/> = the override if set, else
/// <see cref="ComputedBatchMoney"/> (always shown). <see cref="OverrideSetBeforeProduce"/>: the override predates the
/// produce, so the ingredients actually used may differ from what it was set against.
/// FIX-6 (N2): <see cref="Servings"/> is the per-meal divisor - planned: the servings the order's whole batches make
/// (<c>ceil(RequestedServings ÷ yield) × yield</c>); produced: the batch's produced quantity. <see cref="RequestedServings"/>
/// is the order's own requested servings («طُلب 100 — يُنتج 118»). <see cref="MealCostLine.UnitValue"/> is rounded to 4 dp
/// (a rate); null when the line's source is «بلا سعر».
/// </summary>
public sealed record MealCost(
    Guid OrderId, string OrderNumber, string MealNameAr, string Status, string Basis, bool EstimatesLive, decimal Servings,
    IReadOnlyList<MealCostLine> Lines, decimal ComputedBatchMoney, MealCostOverride? Override, bool OverrideSetBeforeProduce,
    decimal BatchMoney, decimal MoneyPerMeal, decimal ComputedMoneyPerMeal, int UnpricedLines, int RequestedServings);

/// <summary><c>GET /api/production-orders/{id}/meal-cost</c> - <c>Kitchen.Costing.View</c> + kitchen scope.</summary>
public sealed record GetMealCostQuery(Guid OrderId) : IQuery<MealCost>;

/// <summary><c>PUT /api/production-orders/{id}/batch-money</c> - <c>Kitchen.Costing.Manage</c> + kitchen writable scope.
/// <see cref="Amount"/> null clears the override; a note is required when an amount is set.</summary>
public sealed record SetBatchMoneyCommand(Guid OrderId, decimal? Amount, string? Note) : ICommand<MealCost>;
