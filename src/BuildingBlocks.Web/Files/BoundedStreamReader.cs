namespace BuildingBlocks.Web.Files;

/// <summary>
/// H13's chunked-copy size guard (Hr), promoted here at N7 for Inventory's own proof-of-receipt
/// upload to share rather than duplicate. Reads in bounded chunks and aborts the moment the
/// running total would exceed <paramref name="maxBytes"/> passed to <see cref="ReadAsync"/> -
/// never trusting a pre-known <c>Stream.Length</c>/<c>IFormFile.Length</c> for that decision.
/// </summary>
public static class BoundedStreamReader
{
    private const int ChunkSize = 64 * 1024;

    public static async Task<byte[]?> ReadAsync(Stream stream, long maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[ChunkSize];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
        }

        return buffer.ToArray();
    }
}
