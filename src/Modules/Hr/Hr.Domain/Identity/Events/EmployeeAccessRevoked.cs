namespace Hr.Domain.Identity.Events;

/// <summary>Raised alongside <see cref="Employee.RevokeAccess"/> and the status-to-access cascade
/// in <see cref="Employee.ChangeStatus"/> (FR-ACT-002, FR-EMP-007). Stamp-invalidating - live
/// sessions must be invalidated within 60 s.</summary>
internal sealed record EmployeeAccessRevoked(Guid EmployeeId, DateTimeOffset OccurredAt) : IStampInvalidatingEvent
{
    public Guid AffectedUserId => EmployeeId;
}
