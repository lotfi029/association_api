using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Attachments;

/// <summary>
/// INV2 plan §2.1: a file attached to a stock entry or count (proof of receipt, signature, other). Polymorphic owner, no
/// FK (<see cref="OwnerType"/> + <see cref="OwnerId"/>). The bytes live in <c>IFileStorage</c> under
/// <c>Inventory/&lt;owner&gt;/&lt;id&gt;/&lt;guid&gt;.&lt;ext&gt;</c>; this row is the metadata. S5 migrates every
/// <c>DistributionProofFile</c> here with the same Id and path. Removing one only marks it inactive - the file stays on
/// disk (BR-007, the N7 proof-file rule).
/// </summary>
internal sealed class Attachment : Entity, IAuditable
{
    /// <summary>Review D-F3: at least the old proof file's width (260), so S5 moves every row as is.</summary>
    public const int OriginalNameMaxLength = 260;

    private Attachment()
    {
    }

    private Attachment(
        AttachmentOwnerType ownerType, Guid ownerId, AttachmentKind kind, string originalName, string relativePath, string contentType,
        long sizeBytes, string? sha256, Guid uploadedBy)
    {
        OwnerType = ownerType;
        OwnerId = ownerId;
        Kind = kind;
        OriginalName = originalName;
        RelativePath = relativePath;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        Sha256 = sha256;
        UploadedByEmployeeId = uploadedBy;
    }

    public AttachmentOwnerType OwnerType { get; private set; }
    public Guid OwnerId { get; private set; }
    public AttachmentKind Kind { get; private set; }
    public string OriginalName { get; private set; } = null!;
    public string RelativePath { get; private set; } = null!;
    public string ContentType { get; private set; } = null!;
    public long SizeBytes { get; private set; }
    public string? Sha256 { get; private set; }
    public Guid UploadedByEmployeeId { get; private set; }

    public static Result<Attachment> Create(
        AttachmentOwnerType ownerType, Guid ownerId, AttachmentKind kind, string originalName, string relativePath, string contentType,
        long sizeBytes, string? sha256, Guid uploadedBy)
    {
        if (ownerId == Guid.Empty || uploadedBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(originalName) || DomainErrors.Blank(relativePath) || DomainErrors.Blank(contentType))
        {
            return DomainErrors.ValueRequired;
        }

        if (originalName.Length > OriginalNameMaxLength)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (sizeBytes <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new Attachment(ownerType, ownerId, kind, originalName, relativePath, contentType, sizeBytes, sha256, uploadedBy);
    }

    public void MarkRemoved() => SetActive(false);
}
