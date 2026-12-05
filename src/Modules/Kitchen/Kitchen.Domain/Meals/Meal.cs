using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Meals;

/// <summary>KV2 (BRD ME-1…5): code (<c>MEAL_</c>), name, category, unit, shelf life (stored in hours, entered in hours or
/// days), description. D2: a meal has no sponsor. Recipes are <c>RecipeVersions</c>.</summary>
internal sealed class Meal : Entity, IAuditable
{
    private Meal()
    {
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public Guid? CategoryId { get; private set; }
    public string UnitLabel { get; private set; } = null!;
    public int ShelfLifeHours { get; private set; }
    public ShelfLifeUnit ShelfLifeUnit { get; private set; }
    public string? Description { get; private set; }

    /// <summary>The inventory item its ready meals are held as in a warehouse, created on the first move.</summary>
    public Guid? StockItemId { get; private set; }

    public void SetStockItem(Guid itemId) => StockItemId = itemId;

    public static Result<Meal> Create(string code, string nameAr, Guid? categoryId, string? unitLabel, int shelfLife, ShelfLifeUnit unit, string? description)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        Meal m = new() { Code = code };
        Result set = m.Update(nameAr, categoryId, unitLabel, shelfLife, unit, description);
        return set.IsFailure ? set.Error : m;
    }

    public Result Update(string nameAr, Guid? categoryId, string? unitLabel, int shelfLife, ShelfLifeUnit unit, string? description)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (shelfLife <= 0 || !Enum.IsDefined(unit))
        {
            return DomainErrors.ValueOutOfRange;
        }

        NameAr = nameAr.Trim();
        CategoryId = categoryId;
        UnitLabel = string.IsNullOrWhiteSpace(unitLabel) ? "وجبة" : unitLabel.Trim();
        ShelfLifeUnit = unit;
        ShelfLifeHours = unit == ShelfLifeUnit.Days ? shelfLife * 24 : shelfLife;
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        return Result.Success();
    }

    public int ShelfLifeInUnit => ShelfLifeUnit == ShelfLifeUnit.Days ? ShelfLifeHours / 24 : ShelfLifeHours;

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
