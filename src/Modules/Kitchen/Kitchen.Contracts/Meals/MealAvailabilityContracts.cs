using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Meals;

/// <summary>KS-A2 (P6): one ingredient of an availability check. SE-A2: <see cref="ToRequest"/> = max(0, required -
/// max(0, in kitchen - <see cref="ReservedByReady"/>) - in transit) (was: required -
/// in kitchen - in transit); <see cref="Missing"/> = max(0, toRequest - in the kitchen's store);
/// <see cref="InMainInventory"/> is information only (D6: a transfer could avoid a purchase).</summary>
public sealed record IngredientAvailability(
    Guid ProductId, string ProductNameAr, string? UnitSymbolAr, decimal Required, decimal InKitchen, decimal InTransit,
    decimal ToRequest, decimal InKitchenStore, decimal Missing, decimal InMainInventory, decimal ReservedByReady = 0);

/// <summary>KS-A2 (P6): <see cref="Status"/> is <c>Ready</c> (nothing to request), <c>RequestNeeded</c>
/// (the store covers the rest) or <c>PurchaseNeeded</c> (something is missing). The default store is the
/// kitchen's only active store (null when it has none or several).</summary>
public sealed record MealAvailability(
    Guid MealId, Guid KitchenId, int Servings, DateOnly Date, string Status, bool KitchenHasStore, Guid? StoreWarehouseId, string? StoreNameAr,
    IReadOnlyList<IngredientAvailability> Lines);

public sealed record GetMealAvailabilityQuery(Guid MealId, Guid KitchenId, int Servings, DateOnly Date) : IQuery<MealAvailability>;
