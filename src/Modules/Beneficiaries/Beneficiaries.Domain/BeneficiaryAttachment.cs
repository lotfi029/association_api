using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>BS-A3 (change #2): a document or photo kept on a beneficiary's file. Stored through <c>IFileStorage</c> at
/// <c>Beneficiaries/Beneficiary/&lt;beneficiaryId&gt;/&lt;guid&gt;.&lt;ext&gt;</c> - the path is always a fresh guid, never
/// derived from the client's file name (decision 3), which is kept in <see cref="OriginalName"/> for display and for the
/// download's <c>Content-Disposition</c> only. <see cref="IAuditable"/>: an upload and a removal are both in the audit
/// trail. <b>BR-007 exception (owner-approved):</b> removing an attachment deletes the row and, after commit, the file -
/// the audit row is what keeps the history.</summary>
internal sealed class BeneficiaryAttachment : Entity, IAuditable
{
    public const int MaxTitleLength = 150;
    public const int MaxOriginalNameLength = 260;

    /// <summary>R7: at most this many attachments per beneficiary (409 <c>Beneficiary.AttachmentLimit</c>).</summary>
    public const int MaxPerBeneficiary = 50;

    private BeneficiaryAttachment()
    {
    }

    private BeneficiaryAttachment(
        Guid beneficiaryId, string title, string originalName, string contentType, long sizeBytes, string storagePath,
        string sha256, bool isImage, Guid uploadedByEmployeeId, DateTime uploadedAtUtc)
    {
        BeneficiaryId = beneficiaryId;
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

    public Guid BeneficiaryId { get; private set; }
    public string Title { get; private set; } = null!;

    /// <summary>The client's file name - display and <c>Content-Disposition</c> only, never part of
    /// <see cref="StoragePath"/>.</summary>
    public string OriginalName { get; private set; } = null!;

    public string ContentType { get; private set; } = null!;
    public long SizeBytes { get; private set; }

    /// <summary>Relative to the storage root: <c>Beneficiaries/Beneficiary/&lt;id&gt;/&lt;guid&gt;.&lt;ext&gt;</c>.</summary>
    public string StoragePath { get; private set; } = null!;

    public string Sha256 { get; private set; } = null!;
    public bool IsImage { get; private set; }
    public Guid UploadedByEmployeeId { get; private set; }
    public DateTime UploadedAtUtc { get; private set; }

    public static BeneficiaryAttachment Create(
        Guid beneficiaryId, string title, string originalName, string contentType, long sizeBytes, string storagePath,
        string sha256, bool isImage, Guid uploadedByEmployeeId, DateTime uploadedAtUtc)
    {
        if (beneficiaryId == Guid.Empty)
        {
            throw new ArgumentException("Beneficiary id is required.", nameof(beneficiaryId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(originalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(storagePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);

        return new BeneficiaryAttachment(
            beneficiaryId, title.Trim(), originalName, contentType, sizeBytes, storagePath, sha256, isImage, uploadedByEmployeeId, uploadedAtUtc);
    }
}
