using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Planning;

/// <summary>
/// KV2 (BRD §6, D4): the main plan of one meal in one season (unique). The target is optional (D3: it may go below actual -
/// a warning only). Created automatically (<see cref="IsAuto"/>) the first time an operational plan or a production line needs
/// it. Every change is a <see cref="SeasonMealPlanHistory"/> row.
/// </summary>
internal sealed class SeasonMealPlan : Entity, IAuditable, IKitchenScoped
{
    private SeasonMealPlan()
    {
    }

    public Guid KitchenId { get; private set; }
    public Guid SeasonId { get; private set; }
    public Guid MealId { get; private set; }
    public int? Target { get; private set; }
    public bool IsAuto { get; private set; }
    public string? Notes { get; private set; }

    public static Result<SeasonMealPlan> Create(Guid kitchenId, Guid seasonId, Guid mealId, int? target, bool isAuto, string? notes)
    {
        if (kitchenId == Guid.Empty || seasonId == Guid.Empty || mealId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (target is <= 0)
        {
            return MealPlanErrors.TargetInvalid;
        }

        return new SeasonMealPlan
        {
            KitchenId = kitchenId,
            SeasonId = seasonId,
            MealId = mealId,
            Target = target,
            IsAuto = isAuto,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
        };
    }

    /// <summary>MP-3: any time, with a reason (the caller writes the history row).</summary>
    public Result SetTarget(int? target, string? notes)
    {
        if (target is <= 0)
        {
            return MealPlanErrors.TargetInvalid;
        }

        Target = target;
        Notes = string.IsNullOrWhiteSpace(notes) ? Notes : notes.Trim();
        IsAuto = false;
        return Result.Success();
    }
}

/// <summary>KV2 (BRD MP-4): insert-only history of a meal plan (add / target change).</summary>
internal sealed class SeasonMealPlanHistory
{
    private SeasonMealPlanHistory()
    {
    }

    public Guid Id { get; private set; }
    public Guid MealPlanId { get; private set; }
    public string Action { get; private set; } = null!;
    public int? OldTarget { get; private set; }
    public int? NewTarget { get; private set; }
    public string? Reason { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public DateTime AtUtc { get; private set; }

    public static SeasonMealPlanHistory Record(Guid mealPlanId, string action, int? oldTarget, int? newTarget, string? reason, Guid? employeeId, DateTime atUtc) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            MealPlanId = mealPlanId,
            Action = action,
            OldTarget = oldTarget,
            NewTarget = newTarget,
            Reason = reason,
            EmployeeId = employeeId,
            AtUtc = atUtc,
        };
}
