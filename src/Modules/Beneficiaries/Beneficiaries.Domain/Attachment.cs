using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>BS-A3 (change #2): a document or photo kept on a beneficiary's file. Stored through <c>IFileStorage</c> at
/// <c>Families/Family/&lt;beneficiaryId&gt;/&lt;guid&gt;.&lt;ext&gt;</c> - the path is always a fresh guid, never
/// derived from the client's file name (decision 3), which is kept in <see cref="OriginalName"/> for display and for the
/// download's <c>Content-Disposition</c> only. <see cref="IAuditable"/>: an upload and a removal are both in the audit
/// trail. <b>BR-007 exception (owner-approved):</b> removing an attachment deletes the row and, after commit, the file -
/// the audit row is what keeps the history.</summary>
internal sealed class Attachment : Entity, IAuditable
{
    public const int MaxTitleLength = 150;
    public const int MaxOriginalNameLength = 260;

    /// <summary>R7: at most this many attachments per beneficiary (409 <c>Family.AttachmentLimit</c>).</summary>
    public const int MaxPerFamily = 50;

    private Attachment()
    {
    }

    private Attachment(
        Guid beneficiaryId, string title, string originalName, string contentType, long sizeBytes, string storagePath,
        string sha256, bool isImage, Guid uploadedByEmployeeId, DateTime uploadedAtUtc)
    {
        FamilyId = beneficiaryId;
        Title = title;
        OriginalName = originalName;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        StoragePath = storagePath;
        Sha256 = sha256;
        IsImage = isImage;
        UploadedByEmployeeId = uploadedByEmployeeId;
        UploadedAtUtc = uploadedAtUtc;
    }

    public Guid FamilyId { get; private set; }

    /// <summary>FC A1 (ERD v4 §3.2): the person the file is about, optional (null = the family's own file). Set by A3's need
    /// documents; moves with the person (rule 15).</summary>
    public Guid? BeneficiaryId { get; private set; }

    public string Title { get; private set; } = null!;

    /// <summary>The client's file name - display and <c>Content-Disposition</c> only, never part of
    /// <see cref="StoragePath"/>.</summary>
    public string OriginalName { get; private set; } = null!;

    public string ContentType { get; private set; } = null!;
    public long SizeBytes { get; private set; }

    /// <summary>Relative to the storage root: <c>Families/Family/&lt;id&gt;/&lt;guid&gt;.&lt;ext&gt;</c>.</summary>
    public string StoragePath { get; private set; } = null!;

    public string Sha256 { get; private set; } = null!;
    public bool IsImage { get; private set; }
    public Guid UploadedByEmployeeId { get; private set; }
    public DateTime UploadedAtUtc { get; private set; }

    public static Result<Attachment> Create(
        Guid beneficiaryId, string title, string originalName, string contentType, long sizeBytes, string storagePath,
        string sha256, bool isImage, Guid uploadedByEmployeeId, DateTime uploadedAtUtc)
    {
        if (beneficiaryId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(title))
        {
            return DomainErrors.AttachmentTitleRequired;
        }

        if (DomainErrors.Blank(originalName) || DomainErrors.Blank(contentType) || DomainErrors.Blank(storagePath)
            || DomainErrors.Blank(sha256))
        {
            return DomainErrors.AttachmentFileRequired;
        }

        return new Attachment(
            beneficiaryId, title.Trim(), originalName, contentType, sizeBytes, storagePath, sha256, isImage, uploadedByEmployeeId, uploadedAtUtc);
    }

    /// <summary>FC A1/A3: points the file at one person of the family (or back to the family with null).</summary>
    public void AboutBeneficiary(Guid? beneficiaryId) => BeneficiaryId = beneficiaryId;

    /// <summary>FC A3 (rule 15): a person's file follows them to their new family.</summary>
    public void MoveToFamily(Guid familyId) => FamilyId = familyId;
}
