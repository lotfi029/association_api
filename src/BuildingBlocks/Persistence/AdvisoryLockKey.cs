namespace BuildingBlocks.Persistence;

/// <summary>The key of an <see cref="AdvisoryLock"/> about one row: a 16-bit tag, one per kind of lock, in the high bits and
/// the last 6 bytes of the row's id (a version 7 Guid's random tail) below. Changing how a key is built changes which
/// sessions block each other.</summary>
public static class AdvisoryLockKey
{
    public static long For(long namespaceTag, Guid id)
    {
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (namespaceTag << 48) | tail;
    }
}
