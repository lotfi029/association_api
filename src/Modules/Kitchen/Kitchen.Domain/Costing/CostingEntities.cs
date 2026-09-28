using Kitchen.Domain.Enums;
using SharedKernel;

namespace Kitchen.Domain.Costing;

/// <summary>
/// MC-A1 (M1, C2): the kitchen's manual price list - one price per product unit from <see cref="EffectiveFrom"/>.
/// The price used on a date is the active row with the latest <see cref="EffectiveFrom"/> ≤ that date. Global for now:
/// <see cref="KitchenId"/> is reserved (null = every kitchen). Nothing is deleted; a wrong row is deactivated.
/// </summary>
internal sealed class IngredientPrice : Entity, IAuditable
{
    private IngredientPrice()
    {
    }

    private IngredientPrice(Guid productId, decimal unitPrice, DateOnly effectiveFrom, string? notes)
    {
        ProductId = productId;
        UnitPrice = unitPrice;
        EffectiveFrom = effectiveFrom;
        Notes = notes;
    }

    public Guid ProductId { get; private set; }
    public Guid? KitchenId { get; private set; }
    public decimal UnitPrice { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public string? Notes { get; private set; }

    public static IngredientPrice Create(Guid productId, decimal unitPrice, DateOnly effectiveFrom, string? notes)
    {
        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product is required.", nameof(productId));
        }

        return new IngredientPrice(productId, unitPrice, effectiveFrom, notes);
    }

    public void Update(decimal unitPrice, DateOnly effectiveFrom, string? notes)
    {
        UnitPrice = unitPrice;
        EffectiveFrom = effectiveFrom;
        Notes = notes;
    }

    public void ChangeActive(bool isActive) => SetActive(isActive);
}

/// <summary>MC-A1 (M2): a non-ingredient cost of a meal - per meal (packaging, bread) or per recipe batch (gas).</summary>
internal sealed class MealCostExtra : Entity, IAuditable
{
    private MealCostExtra()
    {
    }

    private MealCostExtra(Guid mealId, string nameAr, CostExtraBasis basis, decimal amount)
    {
        MealId = mealId;
        NameAr = nameAr;
        Basis = basis;
        Amount = amount;
    }

    public Guid MealId { get; private set; }
    public string NameAr { get; private set; } = null!;
    public CostExtraBasis Basis { get; private set; }
    public decimal Amount { get; private set; }

    public static MealCostExtra Create(Guid mealId, string nameAr, CostExtraBasis basis, decimal amount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new MealCostExtra(mealId, nameAr, basis, amount);
    }

    public void Update(string nameAr, CostExtraBasis basis, decimal amount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        Basis = basis;
        Amount = amount;
    }

    public void ChangeActive(bool isActive) => SetActive(isActive);
}

/// <summary>
/// MC-A1 (M3): the meal's standard cost as computed at <see cref="AsOfDate"/> - written by the one writer each time a
/// price, the recipe or the extras change, so reports compare against the standard that was valid then.
/// <see cref="LinesJson"/> is the calculator's per-meal block. Never updated.
/// </summary>
internal sealed class MealStandardCost
{
    private MealStandardCost()
    {
    }

    private MealStandardCost(Guid mealId, DateOnly asOfDate, decimal perMealCost, decimal batchCost, int unpricedCount, string linesJson, DateTime createdAtUtc)
    {
        Id = Guid.CreateVersion7();
        MealId = mealId;
        AsOfDate = asOfDate;
        PerMealCost = perMealCost;
        BatchCost = batchCost;
        UnpricedCount = unpricedCount;
        LinesJson = linesJson;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid MealId { get; private set; }
    public DateOnly AsOfDate { get; private set; }
    public decimal PerMealCost { get; private set; }
    public decimal BatchCost { get; private set; }
    public int UnpricedCount { get; private set; }
    public string LinesJson { get; private set; } = null!;
    public DateTime CreatedAtUtc { get; private set; }

    public static MealStandardCost Snapshot(
        Guid mealId, DateOnly asOfDate, decimal perMealCost, decimal batchCost, int unpricedCount, string linesJson, DateTime createdAtUtc) =>
        new(mealId, asOfDate, perMealCost, batchCost, unpricedCount, linesJson, createdAtUtc);
}

/// <summary>MC-A1 (M4): an extra actually spent on a production order - prefilled at order creation from the meal's
/// extras (per-meal × the servings the batches make, per-batch × batches), editable while the order is open or up to
/// 7 days after produce.</summary>
internal sealed class ProductionOrderExtra : Entity, IAuditable
{
    private ProductionOrderExtra()
    {
    }

    private ProductionOrderExtra(Guid orderId, string nameAr, decimal amount)
    {
        OrderId = orderId;
        NameAr = nameAr;
        Amount = amount;
    }

    public Guid OrderId { get; private set; }
    public string NameAr { get; private set; } = null!;
    public decimal Amount { get; private set; }

    public static ProductionOrderExtra Create(Guid orderId, string nameAr, decimal amount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new ProductionOrderExtra(orderId, nameAr, amount);
    }

    public void Update(string nameAr, decimal amount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        Amount = amount;
    }
}
