using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Costing;

// MC-A1 (§3): the price list, meal extras, the standard cost calculator and order extras. C6: per meal first.

/// <summary>One line of a cost block. <see cref="Kind"/>: Ingredient | Extra. <see cref="PriceSource"/>: Manual (يدوي) |
/// Estimated (تقديري: catalogue, then last receipt) | None (بلا سعر - <see cref="UnitPrice"/> and <see cref="Value"/> null).
/// An extra carries its <see cref="Basis"/> (PerMeal | PerBatch) and no quantity unit.</summary>
public sealed record MealCostLine(
    string Kind, Guid? ProductId, string NameAr, string? UnitNameAr, decimal Quantity, decimal? UnitPrice, decimal? Value, string PriceSource,
    string? Basis = null);

/// <summary><see cref="Total"/> = the priced ingredient values + <see cref="ExtrasTotal"/>; an unpriced ingredient adds
/// nothing and counts in <see cref="UnpricedCount"/> (the ingredient list is always complete).</summary>
public sealed record MealCostBlock(IReadOnlyList<MealCostLine> Lines, decimal IngredientsTotal, decimal ExtrasTotal, decimal Total, int UnpricedCount);

/// <summary>§3.2: the per-meal block first (C6), then N meals, then what the kitchen actually cooks (whole batches) and
/// one recipe batch.</summary>
public sealed record MealStandardCostResult(
    Guid MealId, string MealNameAr, bool MealIsActive, DateOnly Date, int YieldServings, MealCostBlock PerMeal,
    int Servings, MealCostBlock ForServings, int Batches, int ServingsCooked, int ExtraServings, MealCostBlock PerBatch);

public sealed record GetMealStandardCostQuery(Guid MealId, int Servings, DateOnly? Date) : IQuery<MealStandardCostResult>;

public sealed record IngredientPriceItem(Guid Id, Guid ProductId, decimal UnitPrice, DateOnly EffectiveFrom, string? Notes, bool IsActive, DateTime CreatedAtUtc);

/// <summary>One product of the price list: the price effective today (null = none) and every row, newest first.
/// Products used in an active recipe are listed even with no price, so «بلا سعر» can be filtered.</summary>
public sealed record ProductPriceSummary(
    Guid ProductId, string ProductNameAr, string? UnitNameAr, decimal? CurrentPrice, DateOnly? CurrentEffectiveFrom, IReadOnlyList<IngredientPriceItem> History);

public sealed record GetIngredientPricesQuery(Guid? ProductId, bool UnpricedOnly) : IQuery<IReadOnlyList<ProductPriceSummary>>;

public sealed record AddIngredientPriceCommand(Guid ProductId, decimal UnitPrice, DateOnly EffectiveFrom, string? Notes) : ICommand<Guid>;

/// <summary>FIX-2 (B7): only <see cref="Notes"/> and <see cref="IsActive"/> change; a price correction is a new row.
/// <see cref="UnitPrice"/> / <see cref="EffectiveFrom"/> are optional - given and different → 400
/// <c>Costing.PriceImmutable</c>.</summary>
public sealed record UpdateIngredientPriceCommand(Guid Id, decimal? UnitPrice, DateOnly? EffectiveFrom, string? Notes, bool IsActive) : ICommand;

public sealed record MealCostExtraItem(Guid Id, Guid MealId, string NameAr, string Basis, decimal Amount, bool IsActive);

public sealed record GetMealCostExtrasQuery(Guid MealId) : IQuery<IReadOnlyList<MealCostExtraItem>>;

public sealed record AddMealCostExtraCommand(Guid MealId, string NameAr, string Basis, decimal Amount) : ICommand<Guid>;

public sealed record UpdateMealCostExtraCommand(Guid Id, string NameAr, string Basis, decimal Amount) : ICommand;

/// <summary>No hard delete (BR-007): the extra is deactivated.</summary>
public sealed record DeactivateMealCostExtraCommand(Guid Id) : ICommand;

/// <summary>§3.3: every meal's standard cost today - per meal first, per batch second.</summary>
public sealed record MealCostingRow(
    Guid MealId, string Code, string NameAr, bool IsActive, int YieldServings, decimal PerMealCost, decimal BatchCost, int UnpricedCount,
    DateTime? LastSnapshotUtc);

public sealed record GetMealCostingQuery(bool IncludeInactive) : IQuery<IReadOnlyList<MealCostingRow>>;

public sealed record MealStandardCostSnapshotItem(Guid Id, DateOnly AsOfDate, decimal PerMealCost, decimal BatchCost, int UnpricedCount, DateTime CreatedAtUtc);

public sealed record GetMealStandardCostHistoryQuery(Guid MealId) : IQuery<IReadOnlyList<MealStandardCostSnapshotItem>>;

public sealed record ProductionOrderExtraItem(Guid Id, Guid OrderId, string NameAr, decimal Amount);

public sealed record GetProductionOrderExtrasQuery(Guid OrderId) : IQuery<IReadOnlyList<ProductionOrderExtraItem>>;

public sealed record AddProductionOrderExtraCommand(Guid OrderId, string NameAr, decimal Amount) : ICommand<Guid>;

public sealed record UpdateProductionOrderExtraCommand(Guid Id, string NameAr, decimal Amount) : ICommand;
