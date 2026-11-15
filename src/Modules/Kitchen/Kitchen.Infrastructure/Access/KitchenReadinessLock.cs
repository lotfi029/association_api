namespace Kitchen.Infrastructure.Access;

/// <summary>
/// FIX-1 C7 / KV2 (F15): the kitchen advisory lock (tag 0x4B52 "KR", the kitchen id's random tail). Every handler that
/// changes a line's materials or produced quantity - or posts kitchen stock through <c>IKitchenStockPosting</c> - takes it
/// before its first write, after the kitchen row lock (<c>check-readiness-lock.mjs</c>). Re-entrant within a transaction.
/// </summary>
internal static class KitchenReadinessLock
{
    private const long NamespaceTag = 0x4B52;

    public static long KeyFor(Guid kitchenId)
    {
        Span<byte> bytes = stackalloc byte[16];
        kitchenId.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (NamespaceTag << 48) | tail;
    }

    public static Task AcquireAsync(KitchenDbContext db, Guid kitchenId, CancellationToken ct) =>
        BuildingBlocks.Persistence.AdvisoryLock.AcquireXactAsync(db, [KeyFor(kitchenId)], ct);
}
