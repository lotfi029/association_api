using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Meals;

/// <summary>KS-A2 (P1): <see cref="SponsorSupplierId"/>/<see cref="SponsorNameAr"/> appended - the name is
/// resolved server-side (kitchen roles don't hold Suppliers.View).</summary>
public sealed record MealSummary(
    Guid Id, string Code, string NameAr, string? NameEn, int YieldServings, int ShelfLifeHours, bool IsActive,
    Guid? SponsorSupplierId = null, string? SponsorNameAr = null);

public sealed record RecipeIngredientItem(Guid Id, Guid ProductId, decimal QuantityPerYield);

/// <summary>KX (X-D11): <see cref="FrequentExtras"/> - the materials asked for as an approved extra on this meal 3+ times
/// in the last 30 days (in the caller's kitchens): «اقتراح تحديث الوصفة». Never applied automatically (BR-018).</summary>
public sealed record MealDetail(
    Guid Id, string Code, string NameAr, string? NameEn, int YieldServings, int ShelfLifeHours, bool IsActive,
    IReadOnlyList<RecipeIngredientItem> Ingredients, Guid? SponsorSupplierId = null, string? SponsorNameAr = null,
    IReadOnlyList<Reports.FrequentExtraItem>? FrequentExtras = null);

/// <summary>KS-A2 (P1): <paramref name="SponsorId"/> narrows to one sponsor's meals.</summary>
public sealed record GetMealsQuery(bool IncludeInactive, Guid? SponsorId = null) : IQuery<IReadOnlyList<MealSummary>>;

public sealed record GetMealQuery(Guid Id) : IQuery<MealDetail>;

/// <summary>KS-A2 (P1): <paramref name="SponsorSupplierId"/> - an existing, active supplier or donor (any type).</summary>
public sealed record CreateMealCommand(string NameAr, string? NameEn, int YieldServings, int ShelfLifeHours, Guid? SponsorSupplierId = null) : ICommand<Guid>;

public sealed record UpdateMealCommand(
    Guid Id, string NameAr, string? NameEn, int YieldServings, int ShelfLifeHours, Guid? SponsorSupplierId = null) : ICommand;

public sealed record SetMealActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record AddRecipeIngredientCommand(Guid MealId, Guid ProductId, decimal QuantityPerYield) : ICommand<Guid>;

public sealed record UpdateRecipeIngredientCommand(Guid Id, decimal QuantityPerYield) : ICommand;

public sealed record RemoveRecipeIngredientCommand(Guid Id) : ICommand;
