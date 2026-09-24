using SharedKernel;

namespace Kitchen.Domain.Meals;

/// <summary>Plan §1. Unique on <c>(MealId, ProductId)</c> while active (K1's migration). The
/// quantity's fractional/whole rule is enforced by the K3 handler through
/// <c>Inventory.Contracts.ProductRef.AllowsFractions</c> - this entity stores whatever value was
/// already validated.</summary>
internal sealed class RecipeIngredient : Entity, IAuditable
{
    private RecipeIngredient()
    {
    }

    private RecipeIngredient(Guid mealId, Guid productId, decimal quantityPerYield)
    {
        MealId = mealId;
        ProductId = productId;
        QuantityPerYield = quantityPerYield;
    }

    public Guid MealId { get; private set; }
    public Guid ProductId { get; private set; }
    public decimal QuantityPerYield { get; private set; }

    public static RecipeIngredient Create(Guid mealId, Guid productId, decimal quantityPerYield)
    {
        if (mealId == Guid.Empty)
        {
            throw new ArgumentException("Meal id is required.", nameof(mealId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (quantityPerYield <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantityPerYield), "Quantity per yield must be positive.");
        }

        return new RecipeIngredient(mealId, productId, quantityPerYield);
    }

    public void UpdateQuantity(decimal quantityPerYield)
    {
        if (quantityPerYield <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantityPerYield), "Quantity per yield must be positive.");
        }

        QuantityPerYield = quantityPerYield;
    }

    public void Remove() => SetActive(false);
}
