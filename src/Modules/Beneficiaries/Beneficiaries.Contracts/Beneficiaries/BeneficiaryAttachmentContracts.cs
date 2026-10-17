using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

/// <summary>BS-A3: one attachment on a beneficiary's file. <see cref="OriginalName"/> is the client's file name;
/// <see cref="UploadedByNameAr"/> is resolved through Hr's employee directory (null when the employee no longer
/// resolves).</summary>
public sealed record BeneficiaryAttachmentItem(
    Guid Id, string Title, string OriginalName, string ContentType, long SizeBytes, bool IsImage,
    Guid UploadedByEmployeeId, string? UploadedByNameAr, DateTime UploadedAtUtc);

/// <summary>BS-A3: every attachment of one beneficiary, newest first - at most 50 (the per-beneficiary cap), so not
/// paged.</summary>
public sealed record GetBeneficiaryAttachmentsQuery(Guid BeneficiaryId) : IQuery<IReadOnlyList<BeneficiaryAttachmentItem>>;

/// <summary>BS-A3: <see cref="Content"/> is already size-bounded by the endpoint (10 MB → 413).</summary>
public sealed record UploadBeneficiaryAttachmentCommand(Guid BeneficiaryId, string Title, string OriginalFileName, byte[] Content)
    : ICommand<Guid>;

public sealed record GetBeneficiaryAttachmentContentQuery(Guid BeneficiaryId, Guid AttachmentId) : IQuery<BeneficiaryAttachmentContent>;

/// <summary>What the content route streams: the stored path, the server-determined content type and the client's name
/// for <c>Content-Disposition</c>.</summary>
public sealed record BeneficiaryAttachmentContent(string StoragePath, string ContentType, string OriginalName, bool IsImage);

/// <summary>BS-A3: removes the row; the result is the stored path, whose file the endpoint deletes after commit.</summary>
public sealed record RemoveBeneficiaryAttachmentCommand(Guid BeneficiaryId, Guid AttachmentId) : ICommand<string>;
