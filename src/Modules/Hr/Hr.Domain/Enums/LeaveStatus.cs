namespace Hr.Domain.Enums;

/// <summary>Matches <c>hr.leaves.status</c> - do not renumber.</summary>
internal enum LeaveStatus : byte
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4,
}
