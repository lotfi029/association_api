using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Meals;

public sealed record MealSummary(Guid Id, string Code, string NameAr, string? NameEn, int YieldServings, int ShelfLifeHours, bool IsActive);

public sealed record RecipeIngredientItem(Guid Id, Guid ProductId, decimal QuantityPerYield);

public sealed record MealDetail(
    Guid Id, string Code, string NameAr, string? NameEn, int YieldServings, int ShelfLifeHours, bool IsActive,
    IReadOnlyList<RecipeIngredientItem> Ingredients);

public sealed record GetMealsQuery(bool IncludeInactive) : IQuery<IReadOnlyList<MealSummary>>;

public sealed record GetMealQuery(Guid Id) : IQuery<MealDetail>;

public sealed record CreateMealCommand(string NameAr, string? NameEn, int YieldServings, int ShelfLifeHours) : ICommand<Guid>;

public sealed record UpdateMealCommand(Guid Id, string NameAr, string? NameEn, int YieldServings, int ShelfLifeHours) : ICommand;

public sealed record SetMealActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record AddRecipeIngredientCommand(Guid MealId, Guid ProductId, decimal QuantityPerYield) : ICommand<Guid>;

public sealed record UpdateRecipeIngredientCommand(Guid Id, decimal QuantityPerYield) : ICommand;

public sealed record RemoveRecipeIngredientCommand(Guid Id) : ICommand;
