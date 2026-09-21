using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Hr.Infrastructure.Files;

/// <summary>
/// H13, rewritten at FIX-1 (D3). Writes to
/// <c>&lt;root&gt;/HR/Employee/&lt;employeeId&gt;/&lt;guid&gt;.&lt;ext&gt;</c> (FR §21, matching the
/// source's real <c>FileStorage.cs</c> layout exactly, confirmed by research rather than assumed).
/// <c>employeeId</c> and the generated file name are the only path segments derived from caller
/// input, and neither is ever the client's original filename - path traversal via a crafted upload
/// name is structurally impossible, not merely validated against.
/// <para>
/// <b>D3: write-temp-then-commit, not write-then-insert.</b> The pre-FIX-1 shape wrote the final
/// file to disk before the owning <c>EmployeeFile</c> row ever committed - a failed
/// <c>SaveChangesAsync</c> after a successful write (a unique-constraint collision, a dropped
/// connection, anything) left real bytes on disk with no database row pointing at them, forever
/// (nothing in this module ever scans the storage root for orphans). <see cref="WriteTempAsync"/>
/// writes to <c>&lt;final path&gt;.tmp</c> instead; the caller inserts its <c>EmployeeFile</c> row
/// and calls <c>SaveChangesAsync</c> while the bytes are still parked at the temp path, then calls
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
/// has no way to reach a committed <c>EmployeeFile</c>'s real path. A "remove" of an already-
/// committed file is still, as before, a soft delete of the row only
/// (<see cref="Domain.Files.EmployeeFile.MarkRemoved"/>) - the bytes it points at are still never
/// deleted from disk.
/// </para>
/// </summary>
internal sealed class FileStorage(IOptions<FileStorageOptions> options, IHostEnvironment env)
{
    public readonly record struct PendingFileWrite(string RelativePath, string Sha256, string TempFullPath, string FinalFullPath);

    /// <summary>Writes the given content to a temp path beside its eventual final location. Returns
    /// everything a caller needs to build its <c>EmployeeFile</c> row (<c>RelativePath</c>,
    /// <c>Sha256</c>) and to later call <see cref="Commit"/> or <see cref="DeleteAsync"/>.</summary>
    public async Task<PendingFileWrite> WriteTempAsync(Guid employeeId, string extension, byte[] content, CancellationToken ct)
    {
        string relativePath = Path.Combine("HR", "Employee", employeeId.ToString(), $"{Guid.NewGuid()}{extension}");
        string finalFullPath = ResolveFullPath(relativePath);
        string tempFullPath = finalFullPath + ".tmp";

        Directory.CreateDirectory(Path.GetDirectoryName(finalFullPath)!);
        await File.WriteAllBytesAsync(tempFullPath, content, ct);

        string sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        return new PendingFileWrite(relativePath, sha256, tempFullPath, finalFullPath);
    }

    /// <summary>Moves a pending write's temp file into its permanent location. Call only after the
    /// <c>SaveChangesAsync</c> that persists the <c>EmployeeFile</c> row referencing
    /// <see cref="PendingFileWrite.RelativePath"/> has returned without throwing - see the class
    /// doc for why the ordering is the entire point, and for FIX-3's correction that this is not
    /// quite the same as "after the row has committed".</summary>
    public void Commit(PendingFileWrite pending) => File.Move(pending.TempFullPath, pending.FinalFullPath, overwrite: false);

    /// <summary>Deletes an uncommitted temp write after the row that would have referenced it failed
    /// to save. See the class doc for why this does not reintroduce BR-007-violating deletes.</summary>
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

    /// <summary>Resolves a stored <c>EmployeeFile.RelativePath</c> (or a freshly generated one) to
    /// an absolute path, enforcing the same escape check on every call site - D2's download
    /// endpoint reads through this too, not just writes.
    /// <para>
    /// FIX-2 (Part E): a relative <c>RootPath</c> resolves against
    /// <see cref="IHostEnvironment.ContentRootPath"/> explicitly, not the ambient working
    /// directory - <c>Path.GetFullPath(string)</c>'s own default base is
    /// <see cref="Environment.CurrentDirectory"/>, which usually matches the content root when
    /// running via <c>dotnet run</c>/a typical deployment but is not guaranteed to. The committed
    /// default (<c>appsettings.json</c>'s <c>FileStorage:RootPath</c>) was also moved from
    /// <c>"uploads"</c> (inside the content root) to <c>"../ams-modular-uploads"</c> (a sibling of
    /// it) - a deploy process that replaces the app's own content root wholesale (delete-then-
    /// unzip-new-bits, a common pattern) would otherwise destroy every uploaded file along with the
    /// old binaries.
    /// </para>
    /// </summary>
    public string ResolveFullPath(string relativePath)
    {
        string root = Path.GetFullPath(options.Value.RootPath, env.ContentRootPath);
        string fullPath = Path.GetFullPath(Path.Combine(root, relativePath));

        // Defense-in-depth (ported from the source's own 2026-09-10 review finding, FileStorage.cs)
        // even though employeeId/the generated name can never contain ".." - a resolved path that
        // somehow escapes the root is refused rather than trusted.
        if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Resolved file path escapes the configured storage root.");
        }

        return fullPath;
    }
}
