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

internal sealed class GetBeneficiaryAttachmentsValidator : AbstractValidator<GetBeneficiaryAttachmentsQuery>
{
    public GetBeneficiaryAttachmentsValidator() => RuleFor(q => q.BeneficiaryId).NotEmpty();
}

/// <summary>Inventory.Beneficiaries.Attachments.View. Newest first; the uploader's Arabic name through Hr's directory.</summary>
internal sealed class GetBeneficiaryAttachmentsHandler(BeneficiariesDbContext db, IEmployeeDirectory employees)
    : IQueryHandler<GetBeneficiaryAttachmentsQuery, IReadOnlyList<BeneficiaryAttachmentItem>>
{
    public async Task<Result<IReadOnlyList<BeneficiaryAttachmentItem>>> HandleAsync(GetBeneficiaryAttachmentsQuery query, CancellationToken ct = default)
    {
        if (!await db.Beneficiaries.AnyAsync(b => b.Id == query.BeneficiaryId, ct))
        {
            return Result.Failure<IReadOnlyList<BeneficiaryAttachmentItem>>(BeneficiaryErrors.NotFound);
        }

        List<BeneficiaryAttachment> rows = await db.BeneficiaryAttachments.AsNoTracking()
            .Where(a => a.BeneficiaryId == query.BeneficiaryId)
            .OrderByDescending(a => a.UploadedAtUtc).ThenByDescending(a => a.Id)
            .ToListAsync(ct);

        Guid[] uploaderIds = [.. rows.Select(r => r.UploadedByEmployeeId).Distinct()];
        Dictionary<Guid, string> names = uploaderIds.Length == 0
            ? []
            : (await employees.GetAsync(uploaderIds, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);

        IReadOnlyList<BeneficiaryAttachmentItem> items =
        [
            .. rows.Select(r => new BeneficiaryAttachmentItem(
                r.Id, r.Title, r.OriginalName, r.ContentType, r.SizeBytes, r.IsImage, r.UploadedByEmployeeId,
                names.GetValueOrDefault(r.UploadedByEmployeeId), r.UploadedAtUtc)),
        ];
        return Result.Success(items);
    }
}

internal sealed class UploadBeneficiaryAttachmentValidator : AbstractValidator<UploadBeneficiaryAttachmentCommand>
{
    public UploadBeneficiaryAttachmentValidator()
    {
        RuleFor(c => c.BeneficiaryId).NotEmpty();
        RuleFor(c => c.Title).NotEmpty().WithMessage("عنوان المرفق مطلوب.")
            .MaximumLength(BeneficiaryAttachment.MaxTitleLength).WithMessage("عنوان المرفق لا يزيد على 150 حرفًا.");
        RuleFor(c => c.OriginalFileName).NotEmpty().WithMessage("اسم الملف مطلوب.")
            .MaximumLength(BeneficiaryAttachment.MaxOriginalNameLength).WithMessage("اسم الملف لا يزيد على 260 حرفًا.");
        RuleFor(c => c.Content).NotEmpty().WithMessage("الملف فارغ.");
    }
}

/// <summary>Inventory.Beneficiaries.Attachments.Manage. The type is checked on the extension AND the content (one shared
/// magic-byte test, <see cref="FileSignatures"/>); the stored path is a fresh guid under
/// <c>Beneficiaries/Beneficiary/&lt;id&gt;/</c>, never the client's name. The cap is counted under
/// <see cref="AttachmentLock"/>. An inactive beneficiary may still receive documents - attaching moves nothing.
/// <para><b>BS-A8 (review L-A).</b> It takes the beneficiary's link key SHARED (<see cref="BeneficiaryLinkLock"/>, no active
/// check) before <see cref="AttachmentLock"/>, and only then checks the beneficiary exists - so a delete that went first gives
/// 404 here, never a foreign-key 500, and a delete can't remove the beneficiary while this upload is in flight. The handler
/// writes the temp file and saves the row; the file is moved into place by the endpoint AFTER the transaction commits
/// (<see cref="AttachmentUploadState"/>), never inside it.</para></summary>
internal sealed class UploadBeneficiaryAttachmentHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IFileStorage fileStorage, TimeProvider timeProvider, AttachmentUploadState uploadState)
    : ICommandHandler<UploadBeneficiaryAttachmentCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(UploadBeneficiaryAttachmentCommand command, CancellationToken ct = default)
    {
        string extension = Path.GetExtension(command.OriginalFileName).ToLowerInvariant();
        if (!AttachmentRules.Allowed.Contains(extension))
        {
            return Result.Failure<Guid>(BeneficiaryErrors.AttachmentTypeNotAllowed);
        }

        if (!FileSignatures.Matches(extension, command.Content))
        {
            return Result.Failure<Guid>(BeneficiaryErrors.AttachmentContentMismatch);
        }

        await AdvisoryLock.AcquireSharedXactAsync(db, [BeneficiaryLinkLock.KeyFor(command.BeneficiaryId)], ct);
        await AdvisoryLock.AcquireXactAsync(db, [AttachmentLock.KeyFor(command.BeneficiaryId)], ct);
        if (!await db.Beneficiaries.AnyAsync(b => b.Id == command.BeneficiaryId, ct))
        {
            return Result.Failure<Guid>(BeneficiaryErrors.NotFound);
        }

        int count = await db.BeneficiaryAttachments.CountAsync(a => a.BeneficiaryId == command.BeneficiaryId, ct);
        if (count >= BeneficiaryAttachment.MaxPerBeneficiary)
        {
            return Result.Failure<Guid>(BeneficiaryErrors.AttachmentLimit);
        }

        PendingFileWrite pending = await fileStorage.WriteTempAsync("Beneficiaries", "Beneficiary", command.BeneficiaryId, extension, command.Content, ct);

        var attachment = BeneficiaryAttachment.Create(
            command.BeneficiaryId, command.Title, Path.GetFileName(command.OriginalFileName), FileSignatures.ContentTypeFor(extension),
            command.Content.LongLength, pending.RelativePath, pending.Sha256, AttachmentRules.IsImage(extension),
            Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        db.BeneficiaryAttachments.Add(attachment);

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

internal sealed class GetBeneficiaryAttachmentContentValidator : AbstractValidator<GetBeneficiaryAttachmentContentQuery>
{
    public GetBeneficiaryAttachmentContentValidator()
    {
        RuleFor(q => q.BeneficiaryId).NotEmpty();
        RuleFor(q => q.AttachmentId).NotEmpty();
    }
}

/// <summary>Inventory.Beneficiaries.Attachments.View. The attachment must belong to the named beneficiary (404
/// otherwise).</summary>
internal sealed class GetBeneficiaryAttachmentContentHandler(BeneficiariesDbContext db)
    : IQueryHandler<GetBeneficiaryAttachmentContentQuery, BeneficiaryAttachmentContent>
{
    public async Task<Result<BeneficiaryAttachmentContent>> HandleAsync(GetBeneficiaryAttachmentContentQuery query, CancellationToken ct = default)
    {
        BeneficiaryAttachmentContent? content = await db.BeneficiaryAttachments.AsNoTracking()
            .Where(a => a.Id == query.AttachmentId && a.BeneficiaryId == query.BeneficiaryId)
            .Select(a => new BeneficiaryAttachmentContent(a.StoragePath, a.ContentType, a.OriginalName, a.IsImage))
            .FirstOrDefaultAsync(ct);

        return content is null
            ? Result.Failure<BeneficiaryAttachmentContent>(BeneficiaryErrors.AttachmentNotFound)
            : Result.Success(content);
    }
}

internal sealed class RemoveBeneficiaryAttachmentValidator : AbstractValidator<RemoveBeneficiaryAttachmentCommand>
{
    public RemoveBeneficiaryAttachmentValidator()
    {
        RuleFor(c => c.BeneficiaryId).NotEmpty();
        RuleFor(c => c.AttachmentId).NotEmpty();
    }
}

/// <summary>Inventory.Beneficiaries.Attachments.Manage. <b>BR-007 exception (owner-approved, change #2):</b> the row is
/// deleted - a tracked delete, so the audit interceptor records it with the row's values - and the stored path is
/// returned; the endpoint deletes the file only after this command's transaction has committed.</summary>
internal sealed class RemoveBeneficiaryAttachmentHandler(BeneficiariesDbContext db) : ICommandHandler<RemoveBeneficiaryAttachmentCommand, string>
{
    public async Task<Result<string>> HandleAsync(RemoveBeneficiaryAttachmentCommand command, CancellationToken ct = default)
    {
        BeneficiaryAttachment? attachment = await db.BeneficiaryAttachments
            .FirstOrDefaultAsync(a => a.Id == command.AttachmentId && a.BeneficiaryId == command.BeneficiaryId, ct);
        if (attachment is null)
        {
            return Result.Failure<string>(BeneficiaryErrors.AttachmentNotFound);
        }

        db.BeneficiaryAttachments.Remove(attachment);
        await db.SaveChangesAsync(ct);
        return Result.Success(attachment.StoragePath);
    }
}
