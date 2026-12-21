namespace Beneficiaries.Contracts.Needs;

/// <summary>NWF (06 "Links"): the advisory-lock key of one need. Every writer of a need (Beneficiaries) and of a need link
/// (Inventory, Finance) takes it first, sorted, before any module lock - so a need can't change while a document is made from
/// it. Postgres advisory locks are database-wide; built like <c>FamilyLinkLock</c> / <c>PartyLocks</c>.</summary>
public static class NeedLocks
{
    private const long NamespaceTag = 0x4E44; // "ND"

    public static long Key(Guid needId)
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

    /// <summary>The keys of several needs in the one order every writer uses (ascending), so two writers never deadlock.</summary>
    public static long[] Keys(IEnumerable<Guid> needIds) => [.. needIds.Distinct().Select(Key).Distinct().Order()];
}
