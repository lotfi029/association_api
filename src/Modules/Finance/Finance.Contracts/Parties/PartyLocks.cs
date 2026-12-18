namespace Finance.Contracts.Parties;

/// <summary>PTY: the advisory-lock keys of party accounts. Postgres advisory locks are database-wide, so the same key taken
/// on any module's connection serialises against the others. A 16-bit tag in the high bits, the ids' random tail below - built
/// like <c>FamilyLinkLock</c>.</summary>
public static class PartyLocks
{
    private const long AccountTag = 0x5041; // "PA"
    private const long PocketTag = 0x5050;  // "PP"

    /// <summary>"Open the account of this party" (one party type + party id; the association has none).</summary>
    public static long AccountKey(byte partyType, Guid? partyId) =>
        (AccountTag << 48) | ((Tail(partyId ?? Guid.Empty) ^ partyType) & 0xFFFF_FFFF_FFFF);

    /// <summary>"Spend from this pocket's fund" (one party account + one fund) - taken before a pocket's balance is read and an
    /// Out row staged against it.</summary>
    public static long PocketKey(Guid partyAccountId, Guid fundId) =>
        (PocketTag << 48) | ((Tail(partyAccountId) ^ Tail(fundId)) & 0xFFFF_FFFF_FFFF);

    private static long Tail(Guid id)
    {
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return tail;
    }
}
