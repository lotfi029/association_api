using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Masters;

// KV2-K4 (BRD §4.2, §4.3, MD-1): the kitchen masters - meal categories, meals, recipe versions, destinations.

public sealed record MealCategoryItem(Guid Id, string NameAr, bool IsActive);

public sealed record GetMealCategoriesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<MealCategoryItem>>;

public sealed record CreateMealCategoryCommand(string NameAr) : ICommand<Guid>;

public sealed record UpdateMealCategoryCommand(Guid Id, string NameAr) : ICommand;

public sealed record SetMealCategoryActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record UpdateMealCategoryRequest(string NameAr);

public sealed record SetActiveRequest(bool IsActive);

/// <summary>A meal row; <see cref="CurrentVersionId"/> is the active recipe version (new lines take it), null = no recipe yet.</summary>
public sealed record MealSummary(
    Guid Id, string Code, string NameAr, Guid? CategoryId, string? CategoryNameAr, string UnitLabel, int ShelfLife, string ShelfLifeUnit,
    int ShelfLifeHours, string? Description, bool IsActive, Guid? CurrentVersionId, string? CurrentVersionCode, int VersionCount);

public sealed record RecipeVersionSummary(
    Guid Id, string Code, string NameAr, int Version, string Mode, int YieldServings, bool IsCurrent, bool IsFrozen, DateTime? FrozenAtUtc,
    int IngredientCount);

public sealed record MealDetail(MealSummary Meal, IReadOnlyList<RecipeVersionSummary> Versions);

public sealed record GetMealsQuery(string? Search, Guid? CategoryId, bool IncludeInactive) : IQuery<IReadOnlyList<MealSummary>>;

public sealed record GetMealQuery(Guid Id) : IQuery<MealDetail>;

public sealed record CreateMealCommand(string NameAr, Guid? CategoryId, string? UnitLabel, int ShelfLife, string ShelfLifeUnit, string? Description) : ICommand<Guid>;

public sealed record UpdateMealCommand(Guid Id, string NameAr, Guid? CategoryId, string? UnitLabel, int ShelfLife, string ShelfLifeUnit, string? Description) : ICommand;

public sealed record UpdateMealRequest(string NameAr, Guid? CategoryId, string? UnitLabel, int ShelfLife, string ShelfLifeUnit, string? Description);

public sealed record SetMealActiveCommand(Guid Id, bool IsActive) : ICommand;

/// <summary>An ingredient: quantity in its own unit (per serving for Per Meal, per batch for Per Batch), the stock-unit
/// equivalent and the per-serving figure (RC-3).</summary>
public sealed record RecipeIngredientItem(
    Guid Id, Guid ItemId, string? ItemCode, string? ItemNameAr, bool IsTemplate, Guid UomId, decimal Qty, decimal ConversionFactor, decimal StockQty,
    decimal PerServingStockQty, string? Notes, decimal? UnitPrice = null, string PriceSource = "None", decimal? CostPerServing = null);

/// <summary>MCS: <c>CostPerServing</c> = Σ the priced ingredients' cost for one meal (the line's price order - the default kitchen
/// warehouse's rate, else the estimate); <c>CostPerBatch</c> = that × the batch size; <c>UnpricedCount</c> = ingredients with no
/// price (the totals leave them out). Money is null without <c>Kitchen.Costing.View</c>.</summary>
public sealed record RecipeVersionDetail(
    RecipeVersionSummary Version, Guid MealId, string MealNameAr, IReadOnlyList<RecipeIngredientItem> Ingredients,
    decimal? CostPerServing = null, decimal? CostPerBatch = null, int UnpricedCount = 0);

public sealed record GetRecipeVersionQuery(Guid Id) : IQuery<RecipeVersionDetail>;

/// <summary>A new version of a meal's recipe. <see cref="CopyFromVersionId"/> copies that version's ingredients (the usual way
/// to change a frozen recipe - RC-4).</summary>
public sealed record CreateRecipeVersionCommand(Guid MealId, string NameAr, string Mode, int YieldServings, Guid? CopyFromVersionId) : ICommand<Guid>;

public sealed record CreateRecipeVersionRequest(string NameAr, string Mode, int YieldServings, Guid? CopyFromVersionId);

public sealed record UpdateRecipeVersionCommand(Guid Id, string NameAr, string Mode, int YieldServings) : ICommand;

public sealed record UpdateRecipeVersionRequest(string NameAr, string Mode, int YieldServings);

public sealed record AddRecipeIngredientCommand(Guid VersionId, Guid ItemId, Guid? UomId, decimal Qty, string? Notes) : ICommand<Guid>;

public sealed record AddRecipeIngredientRequest(Guid ItemId, Guid? UomId, decimal Qty, string? Notes);

public sealed record UpdateRecipeIngredientCommand(Guid VersionId, Guid IngredientId, Guid? UomId, decimal Qty, string? Notes) : ICommand;

public sealed record UpdateRecipeIngredientRequest(Guid? UomId, decimal Qty, string? Notes);

public sealed record RemoveRecipeIngredientCommand(Guid VersionId, Guid IngredientId) : ICommand;

/// <summary>RC-1: make this version the meal's current one (needs at least one ingredient).</summary>
public sealed record ActivateRecipeVersionCommand(Guid Id) : ICommand;

/// <summary>RC-4: freeze a version by hand (a version used by a production line is frozen automatically).</summary>
public sealed record FreezeRecipeVersionCommand(Guid Id) : ICommand;

public sealed record DestinationItem(Guid Id, string Type, string NameAr, string? Address, string? Contact, bool IsActive);

public sealed record GetDestinationsQuery(string? Search, string? Type, bool IncludeInactive) : IQuery<IReadOnlyList<DestinationItem>>;

public sealed record CreateDestinationCommand(string Type, string NameAr, string? Address, string? Contact) : ICommand<Guid>;

public sealed record UpdateDestinationCommand(Guid Id, string Type, string NameAr, string? Address, string? Contact) : ICommand;

public sealed record UpdateDestinationRequest(string Type, string NameAr, string? Address, string? Contact);

public sealed record SetDestinationActiveCommand(Guid Id, bool IsActive) : ICommand;

