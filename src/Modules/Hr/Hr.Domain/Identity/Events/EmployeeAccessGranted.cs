using SharedKernel;

namespace Hr.Domain.Identity.Events;

/// <summary>Raised alongside <see cref="Employee.GrantAccess"/> by its caller (FR-ACT-001). Not
/// <see cref="IStampInvalidatingEvent"/> - granting access to a user who had none invalidates no
/// existing session.</summary>
internal sealed record EmployeeAccessGranted(Guid EmployeeId, DateTimeOffset OccurredAt) : IDomainEvent;
