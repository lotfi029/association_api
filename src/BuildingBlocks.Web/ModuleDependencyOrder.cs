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
/// <para>
/// split-sup-ben Phase 2: <c>suppliers</c>/<c>beneficiaries</c> appended, not inserted - both are
/// extracted FROM <c>inventory</c> (their own <c>SET SCHEMA</c> migrations move tables OUT of
/// <c>inv</c>), so <c>inventory</c> must still migrate first every time. This list is
/// documentation only (Phase 0's own finding - grepped the whole <c>src/</c> tree; nothing reads
/// it programmatically to sequence anything), so extending it changes no runtime behavior; it
/// still documents the one order that will not fail loudly (a `SET SCHEMA` targeting a schema/
/// table that does not exist yet fails outright).
/// </para>
/// <para>
/// Finance F1: <c>finance</c> appended - its <c>fin</c> schema has no cross-schema foreign key to anything (suppliers,
/// beneficiaries, kitchens, seasons, employees and receipts are all bare <c>Guid</c> columns), and nothing already
/// migrated points at it.
/// </para>
/// <para>
/// Kitchen K1: <c>kitchen</c> appended - its own <c>kit</c> schema has no cross-schema foreign key
/// to anything (every Product/Warehouse/Employee/Beneficiary reference is a bare <c>Guid</c>,
/// FR-INT-INV-001's own rule mirrored here), and Inventory's own K1 addition
/// (<c>KitchenIssues</c>/<c>KitchenReturnReceipts</c>, in <c>inv</c>) is a same-schema addition to
/// an already-migrated module, not a new entry in this list.
/// </para>
/// <para>
/// Notifications (association_docs#292): <c>notifications</c> appended - schema <c>ntf</c> has no foreign key to another schema, and nothing
/// points at it.
/// </para>
/// </summary>
public static class ModuleDependencyOrder
{
    public static readonly IReadOnlyList<string> SchemaOrder =
    [
        "shared",
        "hr",
        "inventory",
        "suppliers",
        "beneficiaries",
        "kitchen",
        "finance",
        "notifications",
    ];
}
