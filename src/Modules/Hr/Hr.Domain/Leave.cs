using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using SharedKernel;

namespace Hr.Domain;

/// <summary>
/// FR-LVE-002/003/004/005/006/007. <see cref="Create"/> is told everything, never queries:
/// overlap (FR-LVE-006) needs other <c>Leave</c> rows and <see cref="TotalDays"/> (FR-LVE-008,
/// excluding non-working days) needs <see cref="Scheduling.WorkingDayPolicy"/> - both are I/O
/// this pure type cannot do. The handler (H15) resolves both before calling <see cref="Create"/>.
/// <para>
/// No file-attachment upload feature is in the 74-feature list (FR-LVE-002's attachment field
/// exists on the schema but nothing in Phase H builds an upload endpoint for it) - the property
/// stays, unused by any endpoint, honestly reflecting that gap rather than hiding it.
/// </para>
/// </summary>
internal sealed class Leave : Entity
{
    private Leave()
    {
    }

    private Leave(
        Guid employeeId, int leaveTypeId, DateOnly startDate, DateOnly endDate, HalfDay halfDay,
        decimal totalDays, string? reason, Guid requestedBy)
    {
        EmployeeId = employeeId;
        LeaveTypeId = leaveTypeId;
        StartDate = startDate;
        EndDate = endDate;
        HalfDay = halfDay;
        TotalDays = totalDays;
        Reason = reason;
        Status = LeaveStatus.Pending;
        RequestedBy = requestedBy;
    }

    public Guid EmployeeId { get; private set; }
    public int LeaveTypeId { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public HalfDay HalfDay { get; private set; }
    public decimal TotalDays { get; private set; }
    public string? Reason { get; private set; }
    public Guid? AttachmentFileId { get; private set; }
    public LeaveStatus Status { get; private set; }
    public Guid RequestedBy { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? DecisionReason { get; private set; }
    public bool BalanceOverridden { get; private set; }

    public Employee Employee { get; private set; } = null!;
    public LeaveType LeaveType { get; private set; } = null!;

    /// <summary>FR-LVE-002/003. Always created Pending - FR-LVE-003's auto-approval for a
    /// <c>RequiresApproval = false</c> type is the caller's next step, a separate
    /// <see cref="Approve"/> call in the same transaction, not something this factory does
    /// itself.</summary>
    public static Result<Leave> Create(
        Guid employeeId, int leaveTypeId, DateOnly startDate, DateOnly endDate, HalfDay halfDay,
        decimal totalDays, string? reason, Guid requestedBy, bool allowsHalfDay, DateTimeOffset now)
    {
        if (endDate < startDate)
        {
            return Result.Failure<Leave>(LeaveErrors.RangeInvalid(startDate, endDate));
        }

        if (!Enum.IsDefined(halfDay))
        {
            return Result.Failure<Leave>(LeaveErrors.HalfDayInvalid);
        }

        if (halfDay != HalfDay.None)
        {
            if (startDate != endDate)
            {
                return Result.Failure<Leave>(LeaveErrors.HalfDayRequiresSingleDay);
            }

            if (!allowsHalfDay)
            {
                return Result.Failure<Leave>(LeaveErrors.HalfDayNotAllowed);
            }
        }

        // A range that is entirely non-working days computes zero working days and is
        // meaningless.
        if (totalDays <= 0)
        {
            return Result.Failure<Leave>(LeaveErrors.ZeroDays);
        }

        return new Leave(
            employeeId, leaveTypeId, startDate, endDate, halfDay, totalDays,
            string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), requestedBy)
        {
            RequestedAt = now,
        };
    }

    /// <summary>
    /// FR-LVE-003/004. Only a Pending leave can be approved - covers both a manager's real
    /// decision and the auto-approval for a <c>RequiresApproval = false</c> type, which is this
    /// method called with the requester as <paramref name="decidedBy"/> right after
    /// <see cref="Create"/> succeeds. <b>Self-approval (FR-LVE-004) is not checked here</b> - the
    /// manual Approve command (H16) forbids it; the auto-approval path legitimately sets
    /// <c>DecidedBy = EmployeeId</c>.
    /// </summary>
    public Result Approve(Guid decidedBy, string? decisionReason, DateTimeOffset now)
    {
        if (Status != LeaveStatus.Pending)
        {
            return Result.Failure(LeaveErrors.NotPending);
        }

        Status = LeaveStatus.Approved;
        DecidedBy = decidedBy;
        DecidedAt = now;
        DecisionReason = string.IsNullOrWhiteSpace(decisionReason) ? null : decisionReason.Trim();
        return Result.Success();
    }

    /// <summary>FR-LVE-004. <paramref name="decisionReason"/> is mandatory, unlike
    /// <see cref="Approve"/>.</summary>
    public Result Reject(Guid decidedBy, string decisionReason, DateTimeOffset now)
    {
        if (Status != LeaveStatus.Pending)
        {
            return Result.Failure(LeaveErrors.NotPending);
        }

        if (string.IsNullOrWhiteSpace(decisionReason))
        {
            return Result.Failure(LeaveErrors.RejectReasonRequired);
        }

        Status = LeaveStatus.Rejected;
        DecidedBy = decidedBy;
        DecidedAt = now;
        DecisionReason = decisionReason.Trim();
        return Result.Success();
    }

    /// <summary>
    /// FR-LVE-005. A Rejected or already-Cancelled leave cannot be cancelled again - only
    /// Pending and Approved can transition here. The "own Pending only" / "another's Approved
    /// future only" split, and the today-or-earlier cutoff, are the caller's job (H16) - they
    /// need the acting employee's identity and today's date, neither of which this method has.
    /// </summary>
    public Result Cancel(Guid decidedBy, string? decisionReason, DateTimeOffset now)
    {
        if (Status is not (LeaveStatus.Pending or LeaveStatus.Approved))
        {
            return Result.Failure(LeaveErrors.CannotCancel);
        }

        Status = LeaveStatus.Cancelled;
        DecidedBy = decidedBy;
        DecidedAt = now;
        DecisionReason = string.IsNullOrWhiteSpace(decisionReason) ? null : decisionReason.Trim();
        return Result.Success();
    }

    /// <summary>Set alongside <see cref="Approve"/> when the approver used
    /// <c>HR.Leaves.OverrideBalance</c> to approve over the remaining balance - the column only
    /// records THAT an override happened, never by how much.</summary>
    public void MarkBalanceOverridden() => BalanceOverridden = true;
}
