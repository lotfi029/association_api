namespace BuildingBlocks.Auditing;

/// <summary>FIX-I3: one stored audit row as a module's <see cref="IAuditRedactor"/> sees it.</summary>
public sealed record AuditRowRef(string EntityName, string? EntityId);

/// <summary>
/// FIX-I3: how the global audit log shows one row of a module - <see cref="CanonicalName"/> (the module's current name for a
/// renamed entity, e.g. a pre-release «Beneficiary» family row reads «Family»), <see cref="Hidden"/> (the whole row replaced
/// by <see cref="HiddenLabel"/>: no column, no value) or <see cref="HiddenFields"/> (only these properties removed).
/// </summary>
public sealed record AuditRowView(string CanonicalName, bool Hidden, IReadOnlyCollection<string> HiddenFields, string? HiddenLabel = null);

/// <summary>
/// FIX-I3: a module's rule for showing its own rows in the global audit log (<c>GET /api/audit</c>, Hr). The log reads
/// <c>shared.audit_logs</c> for every module, but only the module that owns an entity knows its renames and which rows are
/// sensitive - so the module plugs that knowledge in here, and the log never re-spells it. Registered by the owning module;
/// the log asks every registered redactor whose <see cref="Module"/> matches a row's <c>Module</c> column.
/// </summary>
public interface IAuditRedactor
{
    /// <summary>The <c>shared.audit_logs.module</c> value this redactor owns (a schema name, e.g. <c>ben</c>).</summary>
    string Module { get; }

    /// <summary>Every stored entity name that reads as <paramref name="canonicalName"/> (the entity filter), itself included.</summary>
    IReadOnlyCollection<string> StoredNames(string canonicalName);

    /// <summary>The view of each row for the CURRENT caller, computed set-based for the page (the module checks its own
    /// sensitive-data permission - Beneficiaries' <c>Members.Health</c>).</summary>
    Task<IReadOnlyDictionary<AuditRowRef, AuditRowView>> ViewAsync(IReadOnlyCollection<AuditRowRef> rows, CancellationToken ct);
}
