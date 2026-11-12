using System.Text.Json;
using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Beneficiaries.Infrastructure.Attachments;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>RVF: the lengths the columns hold - a longer value is a 400, never a 500 (22001).</summary>
internal sealed class UploadNeedDocumentValidator : AbstractValidator<UploadNeedDocumentCommand>
{
    public UploadNeedDocumentValidator()
    {
        RuleFor(c => c.Note).MaximumLength(NeedDocument.NoteMax).WithMessage($"الملاحظة حتى {NeedDocument.NoteMax} حرف.");
        RuleFor(c => c.Title).MaximumLength(Attachment.MaxTitleLength).WithMessage($"العنوان حتى {Attachment.MaxTitleLength} حرف.");
        RuleFor(c => c.OriginalFileName).NotEmpty().WithMessage("اسم الملف مطلوب.")
            .MaximumLength(Attachment.MaxOriginalNameLength).WithMessage($"اسم الملف حتى {Attachment.MaxOriginalNameLength} حرف.");
    }
}

/// <summary>Inventory.Beneficiaries.Attachments.Manage. H5: a need's document is an ordinary family <see cref="Attachment"/>
/// (the same type and content checks, the same 50 cap, the same after-commit move) plus a <see cref="NeedDocument"/> link.</summary>
internal sealed class UploadNeedDocumentHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IFileStorage fileStorage, TimeProvider timeProvider, AttachmentUploadState uploadState)
    : ICommandHandler<UploadNeedDocumentCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(UploadNeedDocumentCommand command, CancellationToken ct = default)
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

        bool health = currentUser.HasHealth();
        Result<Need> loaded = await NeedWrites.LoadNeedAsync(db, command.NeedId, health, ct);
        if (loaded.IsFailure)
        {
            return Result.Failure<Guid>(loaded.Error);
        }

        Need need = loaded.Value!;
        if (!await db.DocumentTypes.AnyAsync(t => t.Id == command.DocumentTypeId && t.IsActive, ct))
        {
            return Result.Failure<Guid>(CaseDataErrors.DocumentTypeNotFound);
        }

        if (command.NeedLineId is Guid lineId && !await db.NeedLines.AnyAsync(l => l.Id == lineId && l.NeedId == need.Id, ct))
        {
            return Result.Failure<Guid>(CaseDataErrors.NeedLineNotFound);
        }

        await AdvisoryLock.AcquireXactAsync(db, [AttachmentLock.KeyFor(need.FamilyId)], ct);
        if (await db.Attachments.CountAsync(a => a.FamilyId == need.FamilyId, ct) >= Attachment.MaxPerFamily)
        {
            return Result.Failure<Guid>(FamilyErrors.AttachmentLimit);
        }

        string title = string.IsNullOrWhiteSpace(command.Title)
            ? $"{need.NeedNumber} — {await db.DocumentTypes.Where(t => t.Id == command.DocumentTypeId).Select(t => t.NameAr).FirstAsync(ct)}"
            : command.Title.Trim();
        PendingFileWrite pending = await fileStorage.WriteTempAsync("Beneficiaries", "Beneficiary", need.FamilyId, extension, command.Content, ct);
        Result<Attachment> created = Attachment.Create(
            need.FamilyId, title.Length > Attachment.MaxTitleLength ? title[..Attachment.MaxTitleLength] : title, Path.GetFileName(command.OriginalFileName),
            FileSignatures.ContentTypeFor(extension), command.Content.LongLength, pending.RelativePath, pending.Sha256, AttachmentRules.IsImage(extension),
            Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        if (created.IsFailure)
        {
            await fileStorage.DeleteAsync(pending, ct);
            return created.Error;
        }

        Attachment attachment = created.Value!;
        attachment.AboutBeneficiary(need.BeneficiaryId); // ERD rule 14: stored with the need's family AND person
        db.Attachments.Add(attachment);
        Result<NeedDocument> document = NeedDocument.Create(need.Id, command.NeedLineId, attachment.Id, command.DocumentTypeId, command.DocumentDate, command.Note);
        if (document.IsFailure)
        {
            return Result.Failure<Guid>(document.Error);
        }

        db.NeedDocuments.Add(document.Value!);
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
        return Result.Success(document.Value!.Id);
    }
}

/// <summary>Inventory.Beneficiaries.Attachments.Manage. The link and its attachment row go (the BS-A3 attachment exception);
/// the endpoint deletes the file after commit.</summary>
internal sealed class DeleteNeedDocumentHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<DeleteNeedDocumentCommand, string>
{
    public async Task<Result<string>> HandleAsync(DeleteNeedDocumentCommand command, CancellationToken ct = default)
    {
        Result<Need> loaded = await NeedWrites.LoadNeedAsync(db, command.NeedId, currentUser.HasHealth(), ct);
        if (loaded.IsFailure)
        {
            return Result.Failure<string>(loaded.Error);
        }

        NeedDocument? document = await db.NeedDocuments.FirstOrDefaultAsync(d => d.Id == command.DocumentId && d.NeedId == command.NeedId, ct);
        Attachment? attachment = document is null ? null : await db.Attachments.FirstOrDefaultAsync(a => a.Id == document.AttachmentId, ct);
        if (document is null || attachment is null)
        {
            return Result.Failure<string>(CaseDataErrors.NeedDocumentNotFound);
        }

        db.NeedDocuments.Remove(document);
        db.Attachments.Remove(attachment);
        await db.SaveChangesAsync(ct);
        return attachment.StoragePath;
    }
}

// ─── waiting list ────────────────────────────────────────────────────────────────────────────────────────────────────────
