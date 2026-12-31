using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks.Persistence;

/// <summary>
/// split-sup-ben/D-SPL-11 &amp; Phase 1. A transaction-scoped Postgres advisory lock
/// (<c>pg_advisory_xact_lock</c>), released automatically when the ambient transaction commits or
/// rolls back - the replacement for a same-schema <c>SELECT ... FOR UPDATE</c> once the locked row
/// moves to another module's own schema and <see cref="DbContext"/>. The lock namespace is
/// Postgres-wide, not per-database-connection or per-module, so two different modules'
/// <see cref="DbContext"/>s calling <see cref="AcquireXactAsync"/> with the same key genuinely
/// serialise against each other - this is the whole point (Inventory's <c>ConfirmDistribution</c>
/// and Beneficiaries' own need-mutation handlers must block on the identical key).
/// </summary>
public static class AdvisoryLock
{
    /// <summary>
    /// Acquires one <c>pg_advisory_xact_lock</c> per distinct key, in ascending order (never the
    /// caller's own encounter order) - two callers that each lock an overlapping, differently
    /// ordered set of keys could otherwise deadlock each other; a fixed global order makes that
    /// impossible. Requires an ambient transaction on <paramref name="db"/> - every command handler
    /// in this solution already runs inside one (<c>DomainEventDispatchDecorator</c>), and a lock
    /// with no surrounding transaction would never release deterministically.
    /// </summary>
    public static async Task AcquireXactAsync(DbContext db, IEnumerable<long> keys, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "AdvisoryLock.AcquireXactAsync requires an ambient transaction - pg_advisory_xact_lock releases " +
                "on commit/rollback, and with no transaction it would never release.");
        }

        foreach (long key in keys.Distinct().Order())
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", ct);
        }
    }

    /// <summary>
    /// BS-A4: the SHARED form (<c>pg_advisory_xact_lock_shared</c>) - any number of holders at once, but
    /// none while someone holds the exclusive lock on the same key (<see cref="AcquireXactAsync"/>), and
    /// the exclusive one waits for every shared holder. Used to make "link to this beneficiary" and
    /// "delete this beneficiary" mutually exclusive without serialising two links against each other.
    /// Same ordering and transaction rules as <see cref="AcquireXactAsync"/>.
    /// </summary>
    public static async Task AcquireSharedXactAsync(DbContext db, IEnumerable<long> keys, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "AdvisoryLock.AcquireSharedXactAsync requires an ambient transaction - pg_advisory_xact_lock_shared releases " +
                "on commit/rollback, and with no transaction it would never release.");
        }

        foreach (long key in keys.Distinct().Order())
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock_shared({key})", ct);
        }
    }

    /// <summary>Takes one key only if it is free now (<c>pg_try_advisory_xact_lock</c>), and answers whether it did - for a job that has
    /// nothing to do while another run of it is on. Same transaction rule as <see cref="AcquireXactAsync"/>.</summary>
    public static async Task<bool> TryAcquireXactAsync(DbContext db, long key, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "AdvisoryLock.TryAcquireXactAsync requires an ambient transaction - pg_try_advisory_xact_lock releases " +
                "on commit/rollback, and with no transaction it would never release.");
        }

        return await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({key}) AS \"Value\"").SingleAsync(ct);
    }
}
