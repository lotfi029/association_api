using Hr.Domain.Enums;
using Hr.Domain.Errors;
using SharedKernel;

namespace Hr.Domain.Files;

/// <summary>
/// H13: metadata for a profile image or contract stored on disk under a configured root (FR §21,
/// CLAUDE.md's answered questions #4). Ported from Association's real <c>shared.StoredFiles</c> -
/// one generic row shape per purpose - but scoped down to just <c>Employee</c> here rather than
/// carrying its <c>Module</c>/<c>EntityType</c> discriminators: this port has exactly one entity
/// that ever attaches a file, so those columns would encode a generality nothing uses.
/// <para>
/// <b>Every upload inserts a new row - never updates one.</b> Matches the source exactly for both
/// purposes (confirmed by a dedicated H13 research pass against
/// <c>FileStorage.SaveAsync</c>/<c>EmployeeFileService.cs</c>): a contract's "current" version is
/// whichever live row has the highest <see cref="Version"/> for its employee, and a profile
/// image's current file is whichever row <c>Employee.ProfileImageFileId</c> points at - but the
/// row history behind both accumulates the same way. <see cref="MarkRemoved"/> (BR-007: soft
/// delete only) never touches the file on disk, only this row's <c>IsActive</c> flag - matches
/// the source's own explicit doc comment on <c>IFileStorage.RemoveAsync</c>.
/// </para>
/// </summary>
internal sealed class EmployeeFile : Entity, IAuditable
{
    private EmployeeFile()
    {
    }

    private EmployeeFile(
        Guid employeeId, FilePurpose purpose, string originalName, string relativePath,
        string contentType, long sizeBytes, string sha256, int version, Guid uploadedBy)
    {
        EmployeeId = employeeId;
        Purpose = purpose;
        OriginalName = originalName;
        RelativePath = relativePath;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        Sha256 = sha256;
        Version = version;
        UploadedBy = uploadedBy;
    }

    public Guid EmployeeId { get; private set; }
    public FilePurpose Purpose { get; private set; }

    /// <summary>The client-supplied filename - never used to build <see cref="RelativePath"/>
    /// (path-traversal prevention: the on-disk name is always a fresh <c>Guid</c>), kept only for
    /// display and download responses.</summary>
    public string OriginalName { get; private set; } = null!;

    /// <summary><c>&lt;module&gt;/&lt;entityType&gt;/&lt;employeeId&gt;/&lt;guid&gt;.&lt;ext&gt;</c>,
    /// relative to the configured storage root (FR §21) - never an absolute path, so a root move
    /// does not invalidate every row.</summary>
    public string RelativePath { get; private set; } = null!;

    /// <summary>Server-determined from the validated extension, never trusted from the client's
    /// multipart <c>Content-Type</c> header.</summary>
    public string ContentType { get; private set; } = null!;
    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = null!;

    /// <summary>1-based, highest live value per <c>(EmployeeId, Purpose)</c> is "current" for
    /// <see cref="FilePurpose.Contract"/>; for <see cref="FilePurpose.ProfileImage"/> "current" is
    /// instead whichever row <c>Employee.ProfileImageFileId</c> points at - both computed by the
    /// caller, not this entity.</summary>
    public int Version { get; private set; }

    public Guid UploadedBy { get; private set; }

    public static Result<EmployeeFile> Create(
        Guid employeeId, FilePurpose purpose, string originalName, string relativePath,
        string contentType, long sizeBytes, string sha256, int version, Guid uploadedBy)
    {
        if (employeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(originalName))
        {
            return DomainErrors.NameRequired;
        }

        if (DomainErrors.Blank(relativePath))
        {
            return DomainErrors.ValueRequired;
        }

        if (DomainErrors.Blank(contentType))
        {
            return DomainErrors.ValueRequired;
        }

        if (DomainErrors.Blank(sha256))
        {
            return DomainErrors.ValueRequired;
        }

        return new EmployeeFile(employeeId, purpose, originalName, relativePath, contentType, sizeBytes, sha256, version, uploadedBy);
    }

    /// <summary>BR-007: soft delete only. The file itself is never removed from disk - matches the
    /// source's own explicit design (see class doc).</summary>
    public void MarkRemoved() => SetActive(false);
}
