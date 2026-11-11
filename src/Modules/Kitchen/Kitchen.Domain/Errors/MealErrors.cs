using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class MealErrors
{
    public static readonly Error NotFound = Error.NotFound("Meal.NotFound", "Meal was not found.");

    /// <summary>KS-A2 (P1/P2): the sponsor must be an existing, active supplier or donor.</summary>
    public static readonly Error SponsorNotFound = Error.BadRequest("Meal.SponsorNotFound", "The sponsor was not found or is inactive.");

    /// <summary>UOM: the Kitchen works in an item's default unit; an item with none is refused (the code Inventory uses too).</summary>
    public static readonly Error ProductDefaultUnitMissing =
        Error.Conflict("Product.DefaultUnitMissing", "Set the product's default unit first.");

    public static readonly Error ProductNotFound =
        Error.NotFound("Meal.ProductNotFound", "Product was not found.");

    public static readonly Error ProductInactive =
        Error.Conflict("Meal.ProductInactive", "This product is inactive and cannot be used as an ingredient.");

    public static readonly Error QuantityMustBeInteger =
        Error.BadRequest("Meal.QuantityMustBeInteger", "This product's unit does not allow fractional quantities.");

    public static readonly Error DuplicateIngredient =
        Error.Conflict("Meal.DuplicateIngredient", "This product is already an ingredient of this meal.");

    public static readonly Error IngredientNotFound =
        Error.NotFound("Meal.IngredientNotFound", "Recipe ingredient was not found.");
}
