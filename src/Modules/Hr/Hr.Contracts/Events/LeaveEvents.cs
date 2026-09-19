using BuildingBlocks.Events;

namespace Hr.Contracts.Events;

/// <summary>
/// H16. Names match the plan and the source exactly (confirmed by a dedicated research pass).
/// Integration events, not domain events - the source itself publishes these straight from its
/// approval/rejection/cancellation service after each transition, with no domain-event indirection
/// at all (no `IDomainEventHandler` for any of these exists anywhere in the source either). This
/// port follows the mechanism this project's own architecture already provides for exactly this
/// shape - <c>db.Outbox().Enqueue(...)</c>, staged on the same <c>HrDbContext</c> so it commits in
/// the same transaction as the status change, then dispatched post-commit by
/// <c>OutboxProcessor</c>. No consumer exists yet (Inventory/Notification are out of scope) -
/// <c>OutboxProcessor</c> treats zero registered handlers as a successful no-op by design, so
/// publishing with nothing listening is not a gap the way H12's missing stamp-invalidation handler
/// was; there is no H12-shaped finding to close here.
/// <para>
/// Payloads are IDs and one primitive each - matches this project's own architectural rule
/// ("integration event payloads: IDs and primitives only") and the source's own real payload
/// shape exactly, confirmed rather than assumed.
/// </para>
/// </summary>
public sealed record LeaveApproved(Guid EventId, DateTimeOffset OccurredAtUtc, Guid LeaveId, Guid EmployeeId, decimal? OverageDays) : IIntegrationEvent;

public sealed record LeaveRejected(Guid EventId, DateTimeOffset OccurredAtUtc, Guid LeaveId, Guid EmployeeId) : IIntegrationEvent;

public sealed record LeaveCancelled(Guid EventId, DateTimeOffset OccurredAtUtc, Guid LeaveId, Guid EmployeeId) : IIntegrationEvent;
