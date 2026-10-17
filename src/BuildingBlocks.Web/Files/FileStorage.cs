using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace BuildingBlocks.Web.Files;

/// <summary>
/// H13, rewritten at FIX-1 (D3), promoted from Hr.Infrastructure to BuildingBlocks.Web (N0.3).
/// Writes to <c>&lt;root&gt;/&lt;module&gt;/&lt;entity&gt;/&lt;id&gt;/&lt;guid&gt;.&lt;ext&gt;</c>
/// (FR §21) - <paramref name="module"/>/<paramref name="entity" /> and the generated file name are
/// the only path segments <see cref="WriteTempAsync"/> ever combines, and neither is ever the
/// client's original filename - path traversal via a crafted upload name is structurally
/// impossible, not merely validated against. <b>Generalized (N0.3) from a hardcoded
/// <c>"HR"</c>/<c>"Employee"</c> pair</b> so a second module can share this same service under its
/// own path segments without sharing HR's metadata table - every existing Hr call site now passes
/// those two literals explicitly instead of the method assuming them.
/// <para>
/// <b>D3: write-temp-then-commit, not write-then-insert.</b> The pre-FIX-1 shape wrote the final
/// file to disk before the owning metadata row ever committed - a failed <c>SaveChangesAsync</c>
/// after a successful write (a unique-constraint collision, a dropped connection, anything) left
/// real bytes on disk with no database row pointing at them, forever (nothing in this module ever
/// scans the storage root for orphans). <see cref="WriteTempAsync"/> writes to
/// <c>&lt;final path&gt;.tmp</c> instead; the caller inserts its own metadata row and calls
/// <c>SaveChangesAsync</c> while the bytes are still parked at the temp path, then calls
/// <see cref="Commit"/> to move the temp file into its permanent location once that call has
/// returned without throwing. A caller whose save fails calls <see cref="DeleteAsync"/> on the same
/// <see cref="PendingFileWrite"/> instead.
/// <b>FIX-3 correction:</b> "the save returned without throwing" is not the same moment as "the
/// row has committed" - the calling handler's <c>SaveChangesAsync</c> runs inside an ambient
/// transaction that <c>DomainEventDispatchDecorator</c> commits only after the handler itself
/// returns, so <see cref="Commit"/> can still run against a row a later step in that same request
/// rolls back. This narrows the orphan window (from any save failure down to a commit-path failure
/// after a successful save) rather than closing it - see <c>UploadProfileImageHandler</c>'s own
/// doc comment for the full reasoning and why the remainder is accepted rather than closed.
/// </para>
/// <para>
/// <b><see cref="DeleteAsync"/> is not a BR-007 violation.</b> BR-007 (no hard deletes) protects a
/// committed business record's bytes - a temp write whose row never made it into the database was
/// never a business record to begin with, so there is nothing for BR-007 to protect. This method
/// only ever touches a <see cref="PendingFileWrite.TempFullPath"/> this same instance created; it
/// has no way to reach a committed file's real path. A "remove" of an already-committed file
/// stays, as before, a soft delete of the owning metadata row only - the bytes it points at are
/// still never deleted from disk.
/// </para>
/// </summary>
public sealed class FileStorage(IOptions<FileStorageOptions> options, IHostEnvironment env) : IFileStorage
{
    public async Task<PendingFileWrite> WriteTempAsync(string module, string entity, Guid id, string extension, byte[] content, CancellationToken ct)
    {
        string relativePath = Path.Combine(module, entity, id.ToString(), $"{Guid.NewGuid()}{extension}");
        string finalFullPath = ResolveFullPath(relativePath);
        string tempFullPath = finalFullPath + ".tmp";

        Directory.CreateDirectory(Path.GetDirectoryName(finalFullPath)!);
        await File.WriteAllBytesAsync(tempFullPath, content, ct);

        string sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        return new PendingFileWrite(relativePath, sha256, tempFullPath, finalFullPath);
    }

    public void Commit(PendingFileWrite pending) => File.Move(pending.TempFullPath, pending.FinalFullPath, overwrite: false);

    // ct is accepted for API symmetry with the rest of FileStorage's async surface. Deleting an
    // orphaned temp write is a cleanup path a caller runs from a catch/finally after its own save
    // already failed - it must still run even when the caller's token is already cancelled, so
    // cancellation is intentionally not honored here.
#pragma warning disable IDE0060
    public Task DeleteAsync(PendingFileWrite pending, CancellationToken ct)
#pragma warning restore IDE0060
    {
        if (File.Exists(pending.TempFullPath))
        {
            File.Delete(pending.TempFullPath);
        }

        return Task.CompletedTask;
    }

    /// <summary>BS-A3/A4: the committed-file delete, for the two named BR-007 exceptions only (see
    /// <see cref="IFileStorage.DeleteCommittedAsync"/>). The path is resolved through <see cref="ResolveFullPath"/>, so it can
    /// never escape the root.</summary>
#pragma warning disable IDE0060 // ct: a post-commit cleanup must still run when the request is being torn down
    public Task<bool> DeleteCommittedAsync(string relativePath, CancellationToken ct)
#pragma warning restore IDE0060
    {
        string fullPath = ResolveFullPath(relativePath);
        if (!File.Exists(fullPath))
        {
            return Task.FromResult(false);
        }

        File.Delete(fullPath);
        return Task.FromResult(true);
    }

    /// <summary>
    /// FIX-2 (Part E): a relative <c>RootPath</c> resolves against
    /// <see cref="IHostEnvironment.ContentRootPath"/> explicitly, not the ambient working
    /// directory - <c>Path.GetFullPath(string)</c>'s own default base is
    /// <see cref="Environment.CurrentDirectory"/>, which usually matches the content root when
    /// running via <c>dotnet run</c>/a typical deployment but is not guaranteed to.
    /// </summary>
    /// <summary>RV2 (X-L2): the absolute storage root without a trailing separator. A configured
    /// <c>RootPath</c> ending in a separator (<c>/data/uploads/</c>) used to make the escape check below
    /// compare against <c>/data/uploads//</c> and refuse every path (500 on every upload and download).</summary>
    public static string RootFullPath(FileStorageOptions options, IHostEnvironment env) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.RootPath, env.ContentRootPath));

    public string ResolveFullPath(string relativePath)
    {
        string root = RootFullPath(options.Value, env);
        string fullPath = Path.GetFullPath(Path.Combine(root, relativePath));

        // Defense-in-depth (ported from the source's own 2026-09-10 review finding, FileStorage.cs)
        // even though the module/entity/id segments can never contain ".." - a resolved path that
        // somehow escapes the root is refused rather than trusted.
        if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Resolved file path escapes the configured storage root.");
        }

        return fullPath;
    }
}
