namespace Inventory.Contracts.Beneficiaries;

/// <summary>
/// split-sup-ben/D-SPL-11 &amp; Phase 1. The entitlement-guard lock key, derived from a
/// <see cref="Domain.Beneficiaries.BeneficiaryNeed"/>'s (soon: <c>Beneficiaries.Domain.BeneficiaryNeed</c>'s)
/// own id - a stable 64-bit <c>pg_advisory_xact_lock</c> key shared by Inventory's
/// <c>ConfirmDistribution</c> and (from Phase 4 onward) Beneficiaries' own need-mutation handlers.
/// Lives in <c>Inventory.Contracts</c> for now (both current callers are inside Inventory, before
/// the need table itself moves) and relocates unchanged - same namespace suffix, same bytes, same
/// key for the same need id - to <c>Beneficiaries.Contracts</c> in Phase 4. <b>Never change the key
/// derivation once anything has shipped against it</b>: a different formula would silently stop
/// serialising against locks already held under the old one.
/// </summary>
public static class BeneficiaryNeedLock
{
    /// <summary>
    /// A 16-bit namespace tag (<c>0x4245</c>, ASCII "BE" for Beneficiary) in the high 16 bits of the
    /// 64-bit key, so this lock family can never collide with an unrelated advisory lock elsewhere
    /// in this database - <see cref="AcquireXactAsync"/>'s only other input is the need id's own
    /// random tail, which nothing else in this codebase also feeds into a <c>pg_advisory_xact_lock</c>
    /// call, but the tag makes that true by construction rather than by coincidence.
    /// </summary>
    private const long NamespaceTag = 0x4245;

    /// <summary>
    /// The low 48 bits come from bytes 10-15 of the need id's own byte representation - for a
    /// <see cref="Guid.CreateVersion7"/> id (every id in this codebase), RFC 9562's <c>rand_b</c>
    /// field: pure randomness, never the timestamp or version/variant bits, so two needs created in
    /// the same millisecond still get essentially independent keys.
    /// </summary>
    public static long KeyFor(Guid needId)
    {
        Span<byte> bytes = stackalloc byte[16];
        needId.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (NamespaceTag << 48) | tail;
    }
}
