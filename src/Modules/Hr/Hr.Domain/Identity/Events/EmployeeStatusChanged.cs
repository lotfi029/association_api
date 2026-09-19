using Hr.Domain.Enums;

namespace Hr.Domain.Identity.Events;

/// <summary>Raised for every real transition of <see cref="Employee.ChangeStatus"/> (a
/// same-status call is a no-op and raises nothing). Stamp-invalidating in its own right,
/// independent of whether the status-to-access cascade also raised
/// <see cref="EmployeeAccessRevoked"/> in the same call.</summary>
internal sealed record EmployeeStatusChanged(
    Guid EmployeeId, EmploymentStatus OldStatus, EmploymentStatus NewStatus, DateTimeOffset OccurredAt)
    : IStampInvalidatingEvent
{
    public Guid AffectedUserId => EmployeeId;
}
