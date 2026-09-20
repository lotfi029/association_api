namespace Hr.Domain.Enums;

/// <summary>LEAVE-2. Replaces the deleted <c>LeaveStatus</c> - same four values, renamed
/// alongside the aggregate itself (<c>Leave</c> -&gt; <see cref="Hr.Domain.LeaveRequest"/>) so
/// AMS0002's simple-name matching never confuses the two during the transition.</summary>
internal enum LeaveRequestStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4,
}
