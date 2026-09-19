using Hr.Domain.Enums;

namespace Hr.Domain;

/// <summary>
/// A write-side enforcement projection: one row per calendar day a leave covers, carrying its
/// own <see cref="Status"/> mirrored from the parent <see cref="Leave"/> at every transition
/// (Create, Approve, Reject, Cancel). The point is a filtered-unique-index backstop for
/// FR-LVE-006's non-overlap invariant - one row per calendar day means one collision per day,
/// which a database index can enforce and a CHECK constraint on a date range cannot (H2's
/// configuration adds the unique index on (EmployeeId, LeaveDate) WHERE Status IN (Pending,
/// Approved)).
/// </summary>
internal sealed class LeaveDay
{
    private LeaveDay()
    {
    }

    private LeaveDay(Guid leaveId, Guid employeeId, DateOnly leaveDate, LeaveStatus status)
    {
        LeaveId = leaveId;
        EmployeeId = employeeId;
        LeaveDate = leaveDate;
        Status = status;
    }

    public Guid LeaveId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public DateOnly LeaveDate { get; private set; }
    public LeaveStatus Status { get; private set; }

    /// <summary>One row per calendar day in the leave's range - the handler (H15) loops
    /// StartDate..EndDate once and calls this once per date.</summary>
    public static LeaveDay Create(Guid leaveId, Guid employeeId, DateOnly leaveDate, LeaveStatus status) =>
        new(leaveId, employeeId, leaveDate, status);

    /// <summary>Mirrors the parent Leave's own status transition - called once per existing
    /// child row, never re-creates them. A row leaving Pending/Approved (Reject, Cancel) falls
    /// outside the filtered index and stops blocking anything, while staying present as history
    /// (BR-007).</summary>
    public void SetStatus(LeaveStatus status) => Status = status;
}
