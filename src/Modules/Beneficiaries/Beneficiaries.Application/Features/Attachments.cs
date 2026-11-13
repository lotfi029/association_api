using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using Beneficiaries.Infrastructure.Attachments;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>BS-A3: the file rules for a beneficiary attachment, one place.</summary>
internal static class AttachmentRules
{
    /// <summary>The owner's 10 MB (the endpoint reads at most this many bytes; one more → 413).</summary>
    public const long MaxBytes = 10L * 1024 * 1024;

    public static readonly IReadOnlySet<string> Allowed =
        new HashSet<string>(StringComparer.Ordinal) { ".jpg", ".jpeg", ".png", ".webp", ".pdf", ".doc", ".docx", ".xls", ".xlsx" };

    private static readonly HashSet<string> Images = new(StringComparer.Ordinal) { ".jpg", ".jpeg", ".png", ".webp" };

    public static bool IsImage(string extension) => Images.Contains(extension);
}

/// <summary>BS-A3: serialises uploads to one beneficiary so the 50-attachment cap can't be overshot by two concurrent
/// uploads (each would count 49 and both insert). A 16-bit tag (<c>0x4241</c>, "BA") in the high bits, the beneficiary
/// id's random tail below - built like <c>LeaveEmployeeLock</c>.</summary>
internal static class AttachmentLock
{
    private const long NamespaceTag = 0x4241;

    public static long KeyFor(Guid beneficiaryId)
    {
        Span<byte> bytes = stackalloc byte[16];
        beneficiaryId.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (NamespaceTag << 48) | tail;
    }
}

internal sealed class GetAttachmentsValidator : AbstractValidator<GetAttachmentsQuery>
{
    public GetAttachmentsValidator() => RuleFor(q => q.FamilyId).NotEmpty();
}

/// <summary>Inventory.Families.Attachments.View. Newest first; the uploader's Arabic name through Hr's directory.</summary>
internal sealed class GetAttachmentsHandler(BeneficiariesDbContext db, IEmployeeDirectory employees, ICurrentUser currentUser)
    : IQueryHandler<GetAttachmentsQuery, IReadOnlyList<AttachmentItem>>
{
    public async Task<Result<IReadOnlyList<AttachmentItem>>> HandleAsync(GetAttachmentsQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AnyAsync(b => b.Id == query.FamilyId, ct))
        {
            return Result.Failure<IReadOnlyList<AttachmentItem>>(FamilyErrors.NotFound);
        }

        List<Attachment> rows = await SensitiveAttachments.Visible(db, db.Attachments.AsNoTracking(), currentUser)
            .Where(a => a.FamilyId == query.FamilyId)
            .OrderByDescending(a => a.UploadedAtUtc).ThenByDescending(a => a.Id)
            .ToListAsync(ct);

        Guid[] uploaderIds = [.. rows.Select(r => r.UploadedByEmployeeId).Distinct()];
        Dictionary<Guid, string> names = uploaderIds.Length == 0
            ? []
            : (await employees.GetAsync(uploaderIds, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);

        IReadOnlyList<AttachmentItem> items =
        [
            .. rows.Select(r => new AttachmentItem(
                r.Id, r.Title, r.OriginalName, r.ContentType, r.SizeBytes, r.IsImage, r.UploadedByEmployeeId,
                names.GetValueOrDefault(r.UploadedByEmployeeId), r.UploadedAtUtc)),
        ];
        return Result.Success(items);
    }
}

internal sealed class UploadAttachmentValidator : AbstractValidator<UploadAttachmentCommand>
{
    public UploadAttachmentValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.Title).NotEmpty().WithMessage("عنوان المرفق مطلوب.")
            .MaximumLength(Attachment.MaxTitleLength).WithMessage("عنوان المرفق لا يزيد على 150 حرفًا.");
        RuleFor(c => c.OriginalFileName).NotEmpty().WithMessage("اسم الملف مطلوب.")
            .MaximumLength(Attachment.MaxOriginalNameLength).WithMessage("اسم الملف لا يزيد على 260 حرفًا.");
        RuleFor(c => c.Content).NotEmpty().WithMessage("الملف فارغ.");
    }
}

/// <summary>Inventory.Families.Attachments.Manage. The type is checked on the extension AND the content (one shared
/// magic-byte test, <see cref="FileSignatures"/>); the stored path is a fresh guid under
/// <c>Families/Family/&lt;id&gt;/</c>, never the client's name. The cap is counted under
/// <see cref="AttachmentLock"/>. An inactive beneficiary may still receive documents - attaching moves nothing.
/// <para><b>BS-A8 (review L-A).</b> It takes the beneficiary's link key SHARED (<see cref="FamilyLinkLock"/>, no active
/// check) before <see cref="AttachmentLock"/>, and only then checks the beneficiary exists - so a delete that went first gives
/// 404 here, never a foreign-key 500, and a delete can't remove the beneficiary while this upload is in flight. The handler
/// writes the temp file and saves the row; the file is moved into place by the endpoint AFTER the transaction commits
/// (<see cref="AttachmentUploadState"/>), never inside it.</para></summary>
internal sealed class UploadAttachmentHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IFileStorage fileStorage, TimeProvider timeProvider, AttachmentUploadState uploadState)
    : ICommandHandler<UploadAttachmentCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(UploadAttachmentCommand command, CancellationToken ct = default)
    {
        string extension = Path.GetExtension(command.OriginalFileName).ToLowerInvariant();
        if (!AttachmentRules.Allowed.Contains(extension))
        {
            return Result.Failure<Guid>(FamilyErrors.AttachmentTypeNotAllowed);
        }

        if (!FileSignatures.Matches(extension, command.Content))
        {
            return Result.Failure<Guid>(FamilyErrors.AttachmentContentMismatch);
        }

        await AdvisoryLock.AcquireSharedXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        await AdvisoryLock.AcquireXactAsync(db, [AttachmentLock.KeyFor(command.FamilyId)], ct);
        if (!await db.Families.AnyAsync(b => b.Id == command.FamilyId, ct))
        {
            return Result.Failure<Guid>(FamilyErrors.NotFound);
        }

        int count = await db.Attachments.CountAsync(a => a.FamilyId == command.FamilyId, ct);
        if (count >= Attachment.MaxPerFamily)
        {
            return Result.Failure<Guid>(FamilyErrors.AttachmentLimit);
        }

        PendingFileWrite pending = await fileStorage.WriteTempAsync("Beneficiaries", "Beneficiary", command.FamilyId, extension, command.Content, ct);

        Result<Attachment> attachmentResult = Attachment.Create(
            command.FamilyId, command.Title, Path.GetFileName(command.OriginalFileName), FileSignatures.ContentTypeFor(extension),
            command.Content.LongLength, pending.RelativePath, pending.Sha256, AttachmentRules.IsImage(extension),
            Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime).AddTo(db.Attachments);
        if (attachmentResult.IsFailure)
        {
            await fileStorage.DeleteAsync(pending, ct);
            return attachmentResult.Error;
        }

        Attachment attachment = attachmentResult.Value!;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await fileStorage.DeleteAsync(pending, ct);
            throw;
        }

        uploadState.Pending = pending;
        return Result.Success(attachment.Id);
    }
}

internal sealed class GetAttachmentContentValidator : AbstractValidator<GetAttachmentContentQuery>
{
    public GetAttachmentContentValidator()
    {
        RuleFor(q => q.FamilyId).NotEmpty();
        RuleFor(q => q.AttachmentId).NotEmpty();
    }
}

/// <summary>Inventory.Families.Attachments.View. The attachment must belong to the named beneficiary (404
/// otherwise).</summary>
internal sealed class GetAttachmentContentHandler(BeneficiariesDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetAttachmentContentQuery, AttachmentContent>
{
    public async Task<Result<AttachmentContent>> HandleAsync(GetAttachmentContentQuery query, CancellationToken ct = default)
    {
        AttachmentContent? content = await SensitiveAttachments.Visible(db, db.Attachments.AsNoTracking(), currentUser)
            .Where(a => a.Id == query.AttachmentId && a.FamilyId == query.FamilyId)
            .Select(a => new AttachmentContent(a.StoragePath, a.ContentType, a.OriginalName, a.IsImage))
            .FirstOrDefaultAsync(ct);

        return content is null
            ? Result.Failure<AttachmentContent>(FamilyErrors.AttachmentNotFound)
            : Result.Success(content);
    }
}

internal sealed class RemoveAttachmentValidator : AbstractValidator<RemoveAttachmentCommand>
{
    public RemoveAttachmentValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.AttachmentId).NotEmpty();
    }
}

/// <summary>Inventory.Families.Attachments.Manage. <b>BR-007 exception (owner-approved, change #2):</b> the row is
/// deleted - a tracked delete, so the audit interceptor records it with the row's values - and the stored path is
/// returned; the endpoint deletes the file only after this command's transaction has committed.</summary>
internal sealed class RemoveAttachmentHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<RemoveAttachmentCommand, string>
{
    public async Task<Result<string>> HandleAsync(RemoveAttachmentCommand command, CancellationToken ct = default)
    {
        Attachment? attachment = await SensitiveAttachments.Visible(db, db.Attachments, currentUser)
            .FirstOrDefaultAsync(a => a.Id == command.AttachmentId && a.FamilyId == command.FamilyId, ct);
        if (attachment is null)
        {
            return Result.Failure<string>(FamilyErrors.AttachmentNotFound);
        }

        // RVF: a need document's link is removed as a TRACKED delete (audited), never by the database cascade unseen.
        db.NeedDocuments.RemoveRange(await db.NeedDocuments.Where(d => d.AttachmentId == attachment.Id).ToListAsync(ct));
        db.Attachments.Remove(attachment);
        await db.SaveChangesAsync(ct);
        return Result.Success(attachment.StoragePath);
    }
}

/// <summary>FC A3 (F4): an attachment linked (<c>NeedDocuments</c>) to a SENSITIVE need is health data - without
/// <c>Members.Health</c> it is absent from the list, and the download and the remove answer 404 as if it did not exist.</summary>
internal static class SensitiveAttachments
{
    public static IQueryable<Attachment> Visible(BeneficiariesDbContext db, IQueryable<Attachment> attachments, ICurrentUser currentUser) =>
        Visible(db, attachments, currentUser.HasHealth());

    public static IQueryable<Attachment> Visible(BeneficiariesDbContext db, IQueryable<Attachment> attachments, bool health)
    {
        if (health)
        {
            return attachments;
        }

        IQueryable<Guid> sensitiveNeeds = SensitiveNeeds.NeedIds(db);
        return attachments.Where(a => !db.NeedDocuments.Any(d => d.AttachmentId == a.Id && sensitiveNeeds.Contains(d.NeedId)));
    }
}
