using Kitchen.Domain.Errors;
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

    public static Result<ProductionPlanLine> Create(Guid planId, Guid mealId, int plannedServings)
    {
        if (planId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (mealId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (plannedServings <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new ProductionPlanLine(planId, mealId, plannedServings);
    }
}
