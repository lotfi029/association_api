using BuildingBlocks.Events;

namespace Hr.Contracts.Events;

/// <summary>
/// RV6 (HR-L1): the four employee lifecycle integration events the HR plan (§5) asks for - "publish them anyway", since
/// adding them once consumers exist is far more painful. Published through <c>db.Outbox().Enqueue(...)</c> on
/// <c>HrDbContext</c>, in the same transaction as the change, by <c>CreateEmployee</c>, <c>ChangeEmployeeStatus</c>,
/// <c>GrantEmployeeAccess</c> (both variants) and <c>RevokeEmployeeAccess</c>. No consumer yet (<c>OutboxProcessor</c> treats
/// zero handlers as a successful no-op). Payloads are ids and primitives only.
/// <para>
/// The in-module DOMAIN events <c>Hr.Domain.Identity.Events.EmployeeStatusChanged</c>/<c>EmployeeAccessGranted</c>/
/// <c>EmployeeAccessRevoked</c> (stamp bumps) share these names - a different namespace and assembly; handlers that need
/// both alias this one. <b>Never rename, move or shrink these records once shipped</b> (the outbox stores the
/// assembly-qualified name - K0).
/// </para>
/// </summary>
public sealed record EmployeeHired(Guid EventId, DateTimeOffset OccurredAtUtc, Guid EmployeeId, Guid DepartmentId) : IIntegrationEvent;

/// <summary><paramref name="NewStatus"/> is the <c>EmploymentStatus</c> name (Active, Suspended, OnLeave, Terminated…).</summary>
public sealed record EmployeeStatusChanged(Guid EventId, DateTimeOffset OccurredAtUtc, Guid EmployeeId, string NewStatus) : IIntegrationEvent;

public sealed record EmployeeAccessGranted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid EmployeeId) : IIntegrationEvent;

public sealed record EmployeeAccessRevoked(Guid EventId, DateTimeOffset OccurredAtUtc, Guid EmployeeId) : IIntegrationEvent;
