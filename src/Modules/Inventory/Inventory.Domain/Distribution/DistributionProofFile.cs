using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Distribution;

/// <summary>FR-DST-005 (D-INV-003a). Plan §2.3's own choice, exercised for the first time here:
/// Inventory keeps its own proof-file metadata row in <c>inv</c> rather than sharing HR's
/// <c>EmployeeFile</c> table - matches its shape (client filename kept for display only, the
/// on-disk path is always a fresh <c>Guid</c>, never derived from client input). Exactly one live
/// proof per distribution, unlike a Contract's version history - <see cref="Distribution.ProofFileId"/>
/// is the single pointer; a removed proof's row survives with <see cref="MarkRemoved"/> (BR-007),
/// the file itself never deleted from disk (<c>IFileStorage</c>'s own contract).</summary>
internal sealed class DistributionProofFile : Entity, IAuditable
{
    private DistributionProofFile()
    {
    }

    private DistributionProofFile(Guid distributionId, string originalName, string relativePath, string contentType, long sizeBytes, string sha256, Guid uploadedByEmployeeId)
    {
        DistributionId = distributionId;
        OriginalName = originalName;
        RelativePath = relativePath;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        Sha256 = sha256;
        UploadedByEmployeeId = uploadedByEmployeeId;
    }

    public Guid DistributionId { get; private set; }

    /// <summary>The client-supplied filename - never used to build <see cref="RelativePath"/>,
    /// kept only for display.</summary>
    public string OriginalName { get; private set; } = null!;

    /// <summary><c>inventory/distribution/&lt;distributionId&gt;/&lt;guid&gt;.&lt;ext&gt;</c>,
    /// relative to the configured storage root (FR §21).</summary>
    public string RelativePath { get; private set; } = null!;

    public string ContentType { get; private set; } = null!;
    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = null!;
    public Guid UploadedByEmployeeId { get; private set; }

    public static Result<DistributionProofFile> Create(
        Guid distributionId, string originalName, string relativePath, string contentType, long sizeBytes, string sha256, Guid uploadedByEmployeeId)
    {
        if (distributionId == Guid.Empty)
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

        return new DistributionProofFile(distributionId, originalName, relativePath, contentType, sizeBytes, sha256, uploadedByEmployeeId);
    }

    /// <summary>BR-007: soft delete only. The file itself is never removed from disk.</summary>
    public void MarkRemoved() => SetActive(false);
}
