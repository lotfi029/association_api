using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using SharedKernel;

namespace Hr.Domain;

/// <summary>
/// LEAVE-2. Replaces the deleted <c>Leave</c>/<c>LeaveType</c>/<c>LeaveDay</c>/<c>LeaveBalance</c>
/// machinery with a single record of one of three <see cref="LeaveKind"/>s - no leave-type lookup
/// table, no per-day rows, no cached balance column (<c>GET /api/leaves/summary</c> derives every
/// total live; see the review's H-3/M-1 findings for why a cached column is exactly what this
/// rebuild removes).
/// <para>
/// <b><see cref="Create"/> does structural validation only</b> - same-day/both-times/end-after-start
/// for an hourly permission, a non-inverted range with no times for a vacation - and computes
/// <see cref="Days"/>/<see cref="Hours"/>. The POLICY checks (the hourly caps, the annual balance)
/// need a Settings read and an aggregate query over other requests, which this pure type cannot do
/// (same reasoning the deleted <c>Leave</c>'s own doc comment gave for <c>WorkingDayPolicy</c>) -
/// those live in <c>LeavePolicyValidation</c> (<c>Hr.Application</c>), called by the handler both
/// at request time and, unconditionally, again at approve time (C5: "approve time is authoritative,
/// because balance and policy can both change in between").
/// </para>
/// <para>
/// <see cref="Days"/> and <see cref="Hours"/> are stored because they are what the request was
/// approved for - recomputing them from a later policy change would rewrite history. Only one of
/// the two is meaningful per <see cref="Kind"/>; the other is <c>0</c>.
/// </para>
/// </summary>
internal sealed class LeaveRequest : Entity
{
    private LeaveRequest()
    {
    }

    private LeaveRequest(
        Guid employeeId, LeaveKind kind, DateOnly startDate, DateOnly endDate, TimeOnly? startTime, TimeOnly? endTime,
        decimal days, decimal hours, string? reason, Guid requestedBy, DateTimeOffset now)
    {
        EmployeeId = employeeId;
        Kind = kind;
        StartDate = startDate;
        EndDate = endDate;
        StartTime = startTime;
        EndTime = endTime;
        Days = days;
        Hours = hours;
        Reason = reason;
        Status = LeaveRequestStatus.Pending;
        RequestedBy = requestedBy;
        RequestedAt = now;
    }

    public Guid EmployeeId { get; private set; }
    public LeaveKind Kind { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public TimeOnly? StartTime { get; private set; }
    public TimeOnly? EndTime { get; private set; }
    public decimal Days { get; private set; }
    public decimal Hours { get; private set; }
    public string? Reason { get; private set; }
    public LeaveRequestStatus Status { get; private set; }
    public Guid RequestedBy { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? DecisionReason { get; private set; }

    public Employee Employee { get; private set; } = null!;

    /// <summary>Always created Pending - there is no auto-approval concept in the rebuilt domain
    /// (every request, of every kind, goes through an explicit Approve/Reject, matching the
    /// prototype's own single pending queue).</summary>
    public static Result<LeaveRequest> Create(
        Guid employeeId, LeaveKind kind, DateOnly startDate, DateOnly endDate, TimeOnly? startTime, TimeOnly? endTime,
        string? reason, Guid requestedBy, DateTimeOffset now)
    {
        string? normalizedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        if (kind == LeaveKind.HourlyPermission)
        {
            if (startDate != endDate)
            {
                return Result.Failure<LeaveRequest>(LeaveErrors.HourlySameDayRequired);
            }

            if (startTime is null || endTime is null)
            {
                return Result.Failure<LeaveRequest>(LeaveErrors.HourlyTimesRequired);
            }

            if (endTime <= startTime)
            {
                return Result.Failure<LeaveRequest>(LeaveErrors.HourlyEndAfterStartRequired);
            }

            decimal hours = (decimal)(endTime.Value - startTime.Value).TotalHours;
            return new LeaveRequest(employeeId, kind, startDate, endDate, startTime, endTime, 0m, hours, normalizedReason, requestedBy, now);
        }

        // Annual or unpaid vacation - date range only, no times.
        if (startTime is not null || endTime is not null)
        {
            return Result.Failure<LeaveRequest>(LeaveErrors.HourlyTimesNotAllowed);
        }

        if (endDate < startDate)
        {
            return Result.Failure<LeaveRequest>(LeaveErrors.RangeInvalid(startDate, endDate));
        }

        decimal days = endDate.DayNumber - startDate.DayNumber + 1;
        return new LeaveRequest(employeeId, kind, startDate, endDate, null, null, days, 0m, normalizedReason, requestedBy, now);
    }

    /// <summary>Only a Pending request can be approved. The FR-LVE-004-equivalent self-approval
    /// ban is enforced by the caller (the handler), which has the acting employee's identity -
    /// this method has no notion of who is calling.</summary>
    public Result Approve(Guid decidedBy, DateTimeOffset now)
    {
        if (Status != LeaveRequestStatus.Pending)
        {
            return Result.Failure(LeaveErrors.NotPending);
        }

        Status = LeaveRequestStatus.Approved;
        DecidedBy = decidedBy;
        DecidedAt = now;
        return Result.Success();
    }

    /// <summary><paramref name="decisionReason"/> is mandatory, unlike <see cref="Approve"/>.</summary>
    public Result Reject(Guid decidedBy, string decisionReason, DateTimeOffset now)
    {
        if (Status != LeaveRequestStatus.Pending)
        {
            return Result.Failure(LeaveErrors.NotPending);
        }

        if (string.IsNullOrWhiteSpace(decisionReason))
        {
            return Result.Failure(LeaveErrors.RejectReasonRequired);
        }

        Status = LeaveRequestStatus.Rejected;
        DecidedBy = decidedBy;
        DecidedAt = now;
        DecisionReason = decisionReason.Trim();
        return Result.Success();
    }

    /// <summary>
    /// A Rejected or already-Cancelled request cannot be cancelled again - only Pending and
    /// Approved can transition here. The "own Pending only" / "another's Approved future only"
    /// split, and the already-started cutoff, are the caller's job (it needs the acting employee's
    /// identity and today's local date, neither of which this method has).
    /// </summary>
    public Result Cancel(Guid decidedBy, string? decisionReason, DateTimeOffset now)
    {
        if (Status is not (LeaveRequestStatus.Pending or LeaveRequestStatus.Approved))
        {
            return Result.Failure(LeaveErrors.CannotCancel);
        }

        Status = LeaveRequestStatus.Cancelled;
        DecidedBy = decidedBy;
        DecidedAt = now;
        DecisionReason = string.IsNullOrWhiteSpace(decisionReason) ? null : decisionReason.Trim();
        return Result.Success();
    }
}
