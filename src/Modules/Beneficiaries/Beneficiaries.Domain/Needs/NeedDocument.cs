using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.Needs;

/// <summary>FC A2/A3 (schema v5 §4, H5): links an <c>Attachment</c> (the file, stored by the existing pipeline) to a need,
/// optionally to one of its lines. Removing the document deletes this link and the attachment row (the BS-A3 attachment
/// exception); the file on disk is kept.</summary>
internal sealed class NeedDocument : Entity, IAuditable
{
    public const int NoteMax = 300;

    private NeedDocument()
    {
    }

    public Guid NeedId { get; private set; }
    public Guid? NeedLineId { get; private set; }
    public Guid AttachmentId { get; private set; }
    public Guid DocumentTypeId { get; private set; }
    public DateOnly? DocumentDate { get; private set; }
    public string? Note { get; private set; }

    /// <summary>RVF (DR rule): a factory returns <see cref="Result{T}"/> - ids present, the note within its column.</summary>
    public static Result<NeedDocument> Create(Guid needId, Guid? needLineId, Guid attachmentId, Guid documentTypeId, DateOnly? documentDate, string? note)
    {
        if (needId == Guid.Empty || attachmentId == Guid.Empty || documentTypeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (note is { Length: > NoteMax })
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new NeedDocument
        {
            NeedId = needId,
            NeedLineId = needLineId,
            AttachmentId = attachmentId,
            DocumentTypeId = documentTypeId,
            DocumentDate = documentDate,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        };
    }

    public void MoveToNeed(Guid needId) => NeedId = needId;
}
