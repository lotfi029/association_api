using Kitchen.Domain.Enums;
using SharedKernel;

namespace Kitchen.Domain.Production;

/// <summary>
/// Plan §1, amended by R3 (owner review) and R4 (owner review). <see cref="ProductionDate"/> is
/// nullable and set only by K7's Produce step (<c>OrganizationCalendar.Today</c> at the moment of
/// production, never a client-supplied create-time value) - a backdated order could otherwise
/// consume lots that were already expired "today" while stamping a fresh <see cref="ProducedAtUtc"/>-
/// derived use-by on the resulting meal batch. <see cref="PlanLineId"/> carries a partial unique
/// index (<c>WHERE PlanLineId IS NOT NULL AND Status &lt;&gt; Cancelled</c>, K1's migration) so
/// K9's "generate orders" can regenerate exactly the line whose own order was cancelled, never
/// silently skip it as "already generated."
/// </summary>
internal sealed class ProductionOrder : Entity, IAuditable
{
    private ProductionOrder()
    {
    }

    private ProductionOrder(string number, Guid kitchenId, Guid mealId, Guid? planLineId, int servings)
    {
        Number = number;
        KitchenId = kitchenId;
        MealId = mealId;
        PlanLineId = planLineId;
        Servings = servings;
        Status = ProductionOrderStatus.Draft;
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }
    public Guid MealId { get; private set; }
    public Guid? PlanLineId { get; private set; }
    public int Servings { get; private set; }

    /// <summary>R3: null until <see cref="Produce"/>.</summary>
    public DateOnly? ProductionDate { get; private set; }

    public ProductionOrderStatus Status { get; private set; }
    public decimal TotalCost { get; private set; }
    public decimal ValuedQty { get; private set; }
    public decimal UnvaluedQty { get; private set; }

    public static ProductionOrder Create(string number, Guid kitchenId, Guid mealId, Guid? planLineId, int servings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);

        if (kitchenId == Guid.Empty)
        {
            throw new ArgumentException("Kitchen id is required.", nameof(kitchenId));
        }

        if (mealId == Guid.Empty)
        {
            throw new ArgumentException("Meal id is required.", nameof(mealId));
        }

        if (servings <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(servings), "Servings must be positive.");
        }

        return new ProductionOrder(number, kitchenId, mealId, planLineId, servings);
    }

    public void UpdateServings(int servings)
    {
        if (servings <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(servings), "Servings must be positive.");
        }

        Servings = servings;
    }

    /// <summary>D-KIT-19: Draft only - the handler checks the status before calling.</summary>
    public void Cancel() => Status = ProductionOrderStatus.Cancelled;

    /// <summary>R3: the server-computed date, set here at the moment of production. R15/K7:
    /// costing fields are set in the same call so the entity has no separate "costing applied"
    /// state.</summary>
    public void Produce(DateOnly productionDate, decimal totalCost, decimal valuedQty, decimal unvaluedQty)
    {
        ProductionDate = productionDate;
        Status = ProductionOrderStatus.Produced;
        TotalCost = totalCost;
        ValuedQty = valuedQty;
        UnvaluedQty = unvaluedQty;
    }

    public void MarkLinesChanged() => Touch();
}
