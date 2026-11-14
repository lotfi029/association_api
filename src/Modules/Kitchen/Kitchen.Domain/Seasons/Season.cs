using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Seasons;

/// <summary>
/// SE-A1 (N1, E1/E2): one kitchen's working period (for example «موسم رمضان ١٤٤٨»), numbered
/// <c>SEA_0001</c>. Planned → Active (activating reactivates the kitchen and its store) → Closed (closing
/// deactivates both; allowed only when the close check is empty). At most one Active season per kitchen,
/// enforced by a partial unique index. Nothing is deleted (BR-007).
/// </summary>
internal sealed class Season : Entity, IAuditable
{
    private Season()
    {
    }

    private Season(string code, string nameAr, Guid kitchenId, DateOnly startDate, DateOnly endDate)
    {
        Code = code;
        NameAr = nameAr;
        KitchenId = kitchenId;
        StartDate = startDate;
        EndDate = endDate;
        Status = SeasonStatus.Planned;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public Guid KitchenId { get; private set; }
    public DateOnly StartDate { get; private set; }

    /// <summary>The planned end - informational; a season is never closed automatically.</summary>
    public DateOnly EndDate { get; private set; }

    public SeasonStatus Status { get; private set; }
    public DateTime? ClosedAtUtc { get; private set; }
    public Guid? ClosedByEmployeeId { get; private set; }
    public string? CloseNotes { get; private set; }

    /// <summary>KV2 (BRD SE-1).</summary>
    public string? Description { get; private set; }

    /// <summary>KV2 (BRD SE-4/5, R2): the store balance is carried over to this season, with no movement.</summary>
    public Guid? CarryOverToSeasonId { get; private set; }

    public string? CancelReason { get; private set; }

    public void SetDescription(string? description) => Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    public void SetCarryOver(Guid? seasonId) => CarryOverToSeasonId = seasonId;

    /// <summary>KV2 (BRD SE-6): only a season that produced nothing (the caller checks that).</summary>
    public Result Cancel(string reason)
    {
        if (Status is SeasonStatus.Closed or SeasonStatus.Cancelled)
        {
            return Result.Failure(SeasonErrors.Closed);
        }

        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Status = SeasonStatus.Cancelled;
        CancelReason = reason.Trim();
        return Result.Success();
    }

    public static Result<Season> Create(string code, string nameAr, Guid kitchenId, DateOnly startDate, DateOnly endDate)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return endDate < startDate
            ? Result.Failure<Season>(SeasonErrors.InvalidDates)
            : Result.Success(new Season(code, nameAr, kitchenId, startDate, endDate));
    }

    /// <summary>Planned only - the name and dates of an Active or Closed season are history.</summary>
    public Result Update(string nameAr, DateOnly startDate, DateOnly endDate)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (Status != SeasonStatus.Planned)
        {
            return Result.Failure(SeasonErrors.NotPlanned);
        }

        if (endDate < startDate)
        {
            return Result.Failure(SeasonErrors.InvalidDates);
        }

        NameAr = nameAr;
        StartDate = startDate;
        EndDate = endDate;
        return Result.Success();
    }

    public Result Activate()
    {
        if (Status is SeasonStatus.Closed or SeasonStatus.Cancelled)
        {
            return Result.Failure(SeasonErrors.Closed);
        }

        if (Status == SeasonStatus.Active)
        {
            return Result.Failure(SeasonErrors.AlreadyActive);
        }

        Status = SeasonStatus.Active;
        return Result.Success();
    }

    public Result Close(DateTime nowUtc, Guid? employeeId, string? notes)
    {
        if (Status != SeasonStatus.Active)
        {
            return Result.Failure(Status == SeasonStatus.Closed ? SeasonErrors.Closed : SeasonErrors.NotActive);
        }

        Status = SeasonStatus.Closed;
        ClosedAtUtc = nowUtc;
        ClosedByEmployeeId = employeeId;
        CloseNotes = notes;
        return Result.Success();
    }
}
