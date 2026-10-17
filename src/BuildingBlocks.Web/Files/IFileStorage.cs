namespace BuildingBlocks.Web.Files;

/// <summary>
/// Write-temp-then-commit file storage under a configured root (N0.3 - promoted from
/// Hr.Infrastructure's concrete <c>FileStorage</c>, extracted behind this interface so a second
/// module can share one storage service without sharing the first module's metadata table). See
/// the concrete <c>FileStorage</c>'s own doc comment for the full write-temp-then-commit reasoning
/// (why the ordering against the caller's own <c>SaveChangesAsync</c> is the entire point) and for
/// why <see cref="DeleteAsync"/> is not a BR-007 violation.
/// </summary>
public interface IFileStorage
{
    /// <summary>Writes the given content to a temp path beside its eventual final location, under
    /// <c>&lt;root&gt;/&lt;module&gt;/&lt;entity&gt;/&lt;id&gt;/&lt;guid&gt;.&lt;ext&gt;</c> (FR §21's
    /// layout convention). <paramref name="module"/>/<paramref name="entity"/> are caller-supplied
    /// path segments, never derived from user input, so a caller must pass its own fixed literals
    /// (e.g. <c>"HR"</c>/<c>"Employee"</c>) - the same path-traversal guarantee the original
    /// Hr-only method had, now explicit at the call site instead of hardcoded in the method
    /// body.</summary>
    Task<PendingFileWrite> WriteTempAsync(string module, string entity, Guid id, string extension, byte[] content, CancellationToken ct);

    /// <summary>Moves a pending write's temp file into its permanent location. Call only after the
    /// caller's own save that persists a row referencing <see cref="PendingFileWrite.RelativePath"/>
    /// has returned without throwing.</summary>
    void Commit(PendingFileWrite pending);

    /// <summary>Deletes an uncommitted temp write after the row that would have referenced it
    /// failed to save.</summary>
    Task DeleteAsync(PendingFileWrite pending, CancellationToken ct);

    /// <summary>BS-A3/A4: deletes a COMMITTED file - only for the two owner-approved BR-007 exceptions (removing a beneficiary
    /// attachment, deleting an inactive unlinked beneficiary). Call it after the transaction that removed the row has
    /// committed; a missing file is not an error. Returns whether a file was there.</summary>
    Task<bool> DeleteCommittedAsync(string relativePath, CancellationToken ct);

    /// <summary>Resolves a stored <c>RelativePath</c> (or a freshly generated one) to an absolute
    /// path, refusing one that would resolve outside the configured storage root.</summary>
    string ResolveFullPath(string relativePath);
}
