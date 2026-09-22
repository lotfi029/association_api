namespace BuildingBlocks.Web;

/// <summary>
/// The order module migrations must run in, so a module's cross-schema foreign key never
/// references a table that doesn't exist yet. Ported from dms-modular's own file of the same
/// name, trimmed to what this solution actually builds - one module.
/// <para>
/// <c>shared</c> first, always: the outbox/inbox/audit tables it owns must exist before any
/// module migrates or seeds, since <c>ConfigureOutbox(ownsMigration: false)</c> /
/// <c>ConfigureAudit(ownsMigration: false)</c> map those tables on every module's own context.
/// </para>
/// <para>
/// <c>hr</c> has no cross-schema foreign key to anything - Identity lives inside it (Association's
/// D4; see CLAUDE.md's divergence table). <c>inventory</c> (N0.4) is appended, not inserted -
/// CLAUDE.md's own rule for this module: no FK from <c>inv</c> to <c>hr</c>, Employee references
/// are bare <c>Guid</c> columns with no navigation property (FR-INT-INV-001), so nothing already
/// migrated points outward at the new schema. Extend this list the same way for any future
/// module - never reorder past an existing dependency - following the append-vs-insert rule in
/// dms-modular's <c>adding-a-module.md</c>: append if nothing already migrated points outward at
/// the new schema, insert only where the FK graph requires it.
/// </para>
/// </summary>
public static class ModuleDependencyOrder
{
    public static readonly IReadOnlyList<string> SchemaOrder =
    [
        "shared",
        "hr",
        "inventory",
    ];
}
