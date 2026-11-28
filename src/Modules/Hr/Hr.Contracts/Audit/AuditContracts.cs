using System.Text.Json;
using BuildingBlocks.Messaging;

namespace Hr.Contracts.Audit;

/// <summary>
/// FIX-I3: one row of the read-only audit log (<c>GET /api/audit</c>, <see cref="IdentityPermissions.Audit.View"/>) - a
/// <c>shared.audit_logs</c> row. <see cref="EntityName"/> is the owning module's canonical name (a module's
/// <c>IAuditRedactor</c> maps renamed entities); <see cref="Redacted"/> rows carry no column and no value, only
/// <see cref="RedactedLabel"/> (a sensitive health row read without <c>Members.Health</c>). <see cref="ActorId"/> /
/// <see cref="ActorNameAr"/> are null for a system write (a seeder, a job, the outbox).
/// </summary>
public sealed record AuditLogItem(
    Guid Id, DateTime AtUtc, string Action, string? Module, string EntityName, string? EntityId, Guid? ActorId, string? ActorNameAr,
    IReadOnlyList<string> ChangedColumns, JsonElement? OldValues, JsonElement? NewValues, bool Redacted, string? RedactedLabel,
    string? RequestMethod, string? RequestPath);

/// <summary>FIX-I3: <c>actorId</c> = the employee who made the change; <c>entityName</c> = a canonical entity name (every
/// stored alias is searched); <c>from</c> / <c>to</c> = organisation-local dates, inclusive. 0-based page, newest first.</summary>
public sealed record GetAuditLogQuery(Guid? ActorId, string? EntityName, DateOnly? From, DateOnly? To, int Page, int PageSize)
    : IQuery<AuditLogPage>;

public sealed record AuditLogPage(IReadOnlyList<AuditLogItem> Items, int TotalCount);

/// <summary>FIX-I3: the entity filter's choices - every canonical entity name present in the log, with its module.</summary>
public sealed record AuditEntityOption(string EntityName, string? Module);

public sealed record GetAuditEntitiesQuery : IQuery<IReadOnlyList<AuditEntityOption>>;
