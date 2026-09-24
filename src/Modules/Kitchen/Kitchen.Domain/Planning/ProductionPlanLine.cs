using SharedKernel;

namespace Kitchen.Domain.Planning;

internal sealed class ProductionPlanLine : Entity
{
    private ProductionPlanLine()
    {
    }

    private ProductionPlanLine(Guid planId, Guid mealId, int plannedServings)
    {
        PlanId = planId;
        MealId = mealId;
        PlannedServings = plannedServings;
    }

    public Guid PlanId { get; private set; }
    public Guid MealId { get; private set; }
    public int PlannedServings { get; private set; }

    public static ProductionPlanLine Create(Guid planId, Guid mealId, int plannedServings)
    {
        if (planId == Guid.Empty)
        {
            throw new ArgumentException("Plan id is required.", nameof(planId));
        }

        if (mealId == Guid.Empty)
        {
            throw new ArgumentException("Meal id is required.", nameof(mealId));
        }

        if (plannedServings <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(plannedServings), "Planned servings must be positive.");
        }

        return new ProductionPlanLine(planId, mealId, plannedServings);
    }
}
