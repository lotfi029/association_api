using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Planning;

/// <summary>
/// KV2 (BRD §7, D5, D7): one meal in one season under its meal plan, <c>KOP_</c>. Draft → Approved → InProgress → Completed
/// (actual ≥ planned) or Closed (missed = planned − actual, frozen with the system reason), or Cancelled. It ends only at its
/// end date (the daily job or season close), never early. Late production may turn Closed into Completed while the season is
/// open (<see cref="Reevaluate"/>).
/// </summary>
internal sealed class OperationalPlan : Entity, IAuditable, IKitchenScoped
{
    public const string PeriodEndedReasonAr = "انتهت المدة دون تحقيق المخطط";

    private OperationalPlan()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }
    public Guid SeasonId { get; private set; }
    public Guid MealPlanId { get; private set; }
    public Guid MealId { get; private set; }
    public string NameAr { get; private set; } = null!;
    public int PlannedQty { get; private set; }
    public DateOnly FromDate { get; private set; }
    public DateOnly ToDate { get; private set; }
    public string? Description { get; private set; }
    public OperationalPlanStatus Status { get; private set; }
    public DateOnly? EndedOn { get; private set; }
    public int? MissedQty { get; private set; }
    public MissedReason? MissedReason { get; private set; }
    public string? MissedReasonText { get; private set; }
    public string? CancelReason { get; private set; }

    public bool IsOpen => Status is OperationalPlanStatus.Approved or OperationalPlanStatus.InProgress;

    public static Result<OperationalPlan> Create(
        string number, Guid kitchenId, Guid seasonId, Guid mealPlanId, Guid mealId, string nameAr, int plannedQty, DateOnly from, DateOnly to, string? description)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty || seasonId == Guid.Empty || mealPlanId == Guid.Empty || mealId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        OperationalPlan p = new()
        {
            Number = number,
            KitchenId = kitchenId,
            SeasonId = seasonId,
            MealPlanId = mealPlanId,
            MealId = mealId,
            Status = OperationalPlanStatus.Draft,
        };
        Result set = p.Apply(nameAr, plannedQty, from, to, description);
        return set.IsFailure ? set.Error : p;
    }

    /// <summary>OP-6: Draft/Approved: quantity and dates; InProgress: the dates only.</summary>
    public Result Update(string nameAr, int plannedQty, DateOnly from, DateOnly to, string? description)
    {
        if (Status is not (OperationalPlanStatus.Draft or OperationalPlanStatus.Approved or OperationalPlanStatus.InProgress))
        {
            return OperationalPlanErrors.NotEditable;
        }

        if (Status == OperationalPlanStatus.InProgress && plannedQty != PlannedQty)
        {
            return OperationalPlanErrors.QuantityLocked;
        }

        return Apply(nameAr, plannedQty, from, to, description);
    }

    private Result Apply(string nameAr, int plannedQty, DateOnly from, DateOnly to, string? description)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (plannedQty <= 0)
        {
            return OperationalPlanErrors.QuantityRequired;
        }

        if (to < from)
        {
            return OperationalPlanErrors.InvalidDates;
        }

        NameAr = nameAr.Trim();
        PlannedQty = plannedQty;
        FromDate = from;
        ToDate = to;
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        return Result.Success();
    }

    public Result Approve()
    {
        if (Status != OperationalPlanStatus.Draft)
        {
            return OperationalPlanErrors.InvalidTransition;
        }

        Status = OperationalPlanStatus.Approved;
        return Result.Success();
    }

    /// <summary>The first approved production line linked to the plan starts it.</summary>
    public void MarkInProgress()
    {
        if (Status == OperationalPlanStatus.Approved)
        {
            Status = OperationalPlanStatus.InProgress;
        }
    }

    /// <summary>OP-8: by hand, with a reason. What was produced stays; the rest is missed.</summary>
    public Result Cancel(string reason, int actual, DateOnly today)
    {
        if (Status is OperationalPlanStatus.Completed or OperationalPlanStatus.Closed or OperationalPlanStatus.Cancelled)
        {
            return OperationalPlanErrors.InvalidTransition;
        }

        if (DomainErrors.Blank(reason))
        {
            return OperationalPlanErrors.CancelReasonRequired;
        }

        Status = OperationalPlanStatus.Cancelled;
        CancelReason = reason.Trim();
        EndedOn = today;
        MissedQty = Math.Max(0, PlannedQty - actual);
        return Result.Success();
    }

    /// <summary>OP-7 (D7): the day after <see cref="ToDate"/> (or at season close). Idempotent: an ended plan is unchanged.
    /// Returns whether the status changed.</summary>
    public bool EndIfDue(int actual, DateOnly today, bool force)
    {
        if (!IsOpen || !force && today <= ToDate)
        {
            return false;
        }

        EndedOn = today;
        if (actual >= PlannedQty)
        {
            Status = OperationalPlanStatus.Completed;
            MissedQty = 0;
            MissedReason = null;
            MissedReasonText = null;
        }
        else
        {
            Status = OperationalPlanStatus.Closed;
            MissedQty = PlannedQty - actual;
            MissedReason = Enums.MissedReason.PeriodEnded;
            MissedReasonText = null;
        }

        return true;
    }

    /// <summary>OP-7 late production: while the season is open, a Closed plan whose actual reaches the plan becomes Completed;
    /// a run delete can turn a Completed (ended) plan back into Closed. Returns whether the status changed.</summary>
    public bool Reevaluate(int actual)
    {
        if (Status == OperationalPlanStatus.Closed && actual >= PlannedQty)
        {
            Status = OperationalPlanStatus.Completed;
            MissedQty = 0;
            MissedReason = null;
            MissedReasonText = null;
            return true;
        }

        if (Status == OperationalPlanStatus.Completed && EndedOn is not null && actual < PlannedQty)
        {
            Status = OperationalPlanStatus.Closed;
            MissedQty = PlannedQty - actual;
            MissedReason = Enums.MissedReason.PeriodEnded;
            MissedReasonText = null;
            return true;
        }

        if (Status == OperationalPlanStatus.Closed && MissedQty != PlannedQty - actual)
        {
            MissedQty = Math.Max(0, PlannedQty - actual);
        }

        return false;
    }

    /// <summary>A run delete can take a Completed plan whose period has not ended back to InProgress.</summary>
    public bool ReopenIfNotEnded()
    {
        if (Status == OperationalPlanStatus.Completed && EndedOn is null)
        {
            Status = OperationalPlanStatus.InProgress;
            return true;
        }

        return false;
    }

    /// <summary>§8.3: an optional reason on a Closed or Cancelled plan with missed servings.</summary>
    public Result SetMissedReason(MissedReason reason, string? text)
    {
        if (Status is not (OperationalPlanStatus.Closed or OperationalPlanStatus.Cancelled) || MissedQty is not > 0)
        {
            return OperationalPlanErrors.MissedReasonNotAllowed;
        }

        if (!Enum.IsDefined(reason))
        {
            return DomainErrors.ValueInvalid;
        }

        MissedReason = reason;
        MissedReasonText = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return Result.Success();
    }
}

/// <summary>KV2 (BRD G-6, OP): insert-only history of an operational plan.</summary>
internal sealed class OperationalPlanHistory
{
    private OperationalPlanHistory()
    {
    }

    public Guid Id { get; private set; }
    public Guid PlanId { get; private set; }
    public OperationalPlanStatus? FromStatus { get; private set; }
    public OperationalPlanStatus ToStatus { get; private set; }
    public string? Note { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public DateTime AtUtc { get; private set; }

    public static OperationalPlanHistory Record(Guid planId, OperationalPlanStatus? from, OperationalPlanStatus to, string? note, Guid? employeeId, DateTime atUtc) =>
        new() { Id = Guid.CreateVersion7(), PlanId = planId, FromStatus = from, ToStatus = to, Note = note, EmployeeId = employeeId, AtUtc = atUtc };
}
