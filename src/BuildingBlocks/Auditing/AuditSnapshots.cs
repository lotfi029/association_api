using System.Runtime.CompilerServices;

namespace BuildingBlocks.Auditing;

/// <summary>
/// BS-A4 (R9): extra context for one entity's Delete audit row. A handler that deletes something
/// whose history matters beyond its own columns (a beneficiary: its case-type and priority names, its
/// attachments, the usage counts that allowed the delete) attaches a snapshot to the tracked entity
/// before removing it; <c>AuditSaveChangesInterceptor</c> adds it to that entity's Delete row under
/// <c>old_values.deleteSnapshot</c>. The audit row itself is still built from EF metadata only (B18:
/// <see cref="AuditLog.Record"/> stays internal) - this adds context to the row, never an entity name,
/// action or id. Keyed by the entity instance (a weak table, so nothing outlives the entity); taken
/// once, so a retried save does not repeat it on another row.
/// </summary>
public static class AuditSnapshots
{
    private static readonly ConditionalWeakTable<object, object> Pending = [];

    public static void AttachToDelete(object entity, object snapshot)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(snapshot);
        Pending.AddOrUpdate(entity, snapshot);
    }

    internal static bool TryTake(object entity, out object? snapshot)
    {
        if (Pending.TryGetValue(entity, out snapshot))
        {
            Pending.Remove(entity);
            return true;
        }

        return false;
    }
}
