namespace Hr.Infrastructure.Files;

/// <summary>
/// H13's chunked-copy size guard, called from the upload endpoints before an <c>IFormFile</c>'s
/// stream is ever turned into a plain <c>byte[]</c> command field. Reads in bounded chunks and
/// aborts the moment the running total would exceed <paramref name="maxBytes"/> passed to
/// <see cref="ReadAsync"/> - never trusting a pre-known <c>Stream.Length</c>/<c>IFormFile.Length</c>
/// for that decision, per the plan's own upload-hardening checklist (PROGRESS.md's H11 entry).
/// <para>
/// WBF has no equivalent for this - confirmed by H13's own research pass: the WPF source reads an
/// already-local file whole via <c>File.ReadAllBytesAsync</c> before any command ever runs, because
/// there is no HTTP multipart stream to defend against there. This is new hardening for the web
/// port, not a port of source logic.
/// </para>
/// </summary>
internal static class BoundedStreamReader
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
