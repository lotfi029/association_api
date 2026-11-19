using BuildingBlocks.Events;

namespace Hr.Contracts.Events;

/// <summary>
/// Integration events, not domain events - published straight from the approve/reject/cancel
/// handlers via <c>db.Outbox().Enqueue(...)</c>, staged on the same <c>HrDbContext</c> so each
/// commits in the same transaction as the status change, then dispatched post-commit by
/// <c>OutboxProcessor</c>. No consumer exists yet (Inventory/Notification are out of scope) -
/// <c>OutboxProcessor</c> treats zero registered handlers as a successful no-op by design.
/// <para>
/// LEAVE-2: <c>LeaveApproved</c>'s <c>OverageDays</c> field is gone - it existed for the deleted
/// domain's approve-over-budget escape hatch (<c>HR.Leaves.OverrideBalance</c>), which the
/// rebuilt domain does not have (C5's approve-time re-check is unconditional; see
/// <c>LeavePolicyValidation</c>'s own doc comment). The field would only ever have been null from
/// here on, so it was removed rather than kept as dead weight.
/// </para>
/// <para>
/// Payloads are IDs only - matches this project's own architectural rule ("integration event
/// payloads: IDs and primitives only").
/// </para>
/// <para>
/// HR-REDESIGN (2026-11): the leave feature is removed and nothing publishes these any more. The
/// types stay compiled (K0: an outbox row stores the assembly-qualified name; never delete,
/// rename or move a shipped event type).
/// </para>
/// </summary>
[Obsolete("The leave feature was removed (HR-REDESIGN); kept only so stored outbox rows still resolve.")]
public sealed record LeaveApproved(Guid EventId, DateTimeOffset OccurredAtUtc, Guid LeaveRequestId, Guid EmployeeId) : IIntegrationEvent;

[Obsolete("The leave feature was removed (HR-REDESIGN); kept only so stored outbox rows still resolve.")]
public sealed record LeaveRejected(Guid EventId, DateTimeOffset OccurredAtUtc, Guid LeaveRequestId, Guid EmployeeId) : IIntegrationEvent;

[Obsolete("The leave feature was removed (HR-REDESIGN); kept only so stored outbox rows still resolve.")]
public sealed record LeaveCancelled(Guid EventId, DateTimeOffset OccurredAtUtc, Guid LeaveRequestId, Guid EmployeeId) : IIntegrationEvent;
