using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Files;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Settings;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

/// <summary>
/// Finance.Transactions.Create (D-FIN-23). One optional invoice / receipt scan per document, changeable only while Draft
/// (409 <c>Finance.NotEditable</c>) and by whoever may edit it (the creator; anyone with Create on a system draft). Checked
/// in order: empty (400), the extension against <c>Finance.AttachmentAllowedExtensions</c> (400), the size against
/// <c>Finance.AttachmentMaxMb</c> (400), and the content against its extension through the shared
/// <see cref="FileSignatures"/> magic-byte test (400 - an <c>.exe</c> renamed <c>.pdf</c> fails on content). Stored through
/// <see cref="IFileStorage"/> at <c>Finance/Transaction/{id}</c>; a replaced file stays on disk (nothing is ever deleted,
/// the answered file-storage question #4). The endpoint has already capped the read at the global upload limit.
/// </summary>
internal sealed class UploadTransactionAttachmentHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, IFileStorage fileStorage)
    : ICommandHandler<UploadTransactionAttachmentCommand>
{
    public async Task<Result> HandleAsync(UploadTransactionAttachmentCommand command, CancellationToken ct = default)
    {
        await TransactionLock.LockAsync(db, command.Id, ct);
        FinancialTransaction? doc = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == command.Id, ct);
        if (doc is null)
        {
            return Result.Failure(TransactionErrors.NotFound);
        }

        Result editable = AttachmentRules.CanEdit(doc, Guid.Parse(currentUser.UserId!));
        if (editable.IsFailure)
        {
            return editable;
        }

        string extension = Path.GetExtension(command.FileName ?? string.Empty).ToLowerInvariant();
        Result valid = await AttachmentRules.ValidateAsync(db, extension, command.Content, ct);
        if (valid.IsFailure)
        {
            return valid;
        }

        PendingFileWrite pending = await fileStorage.WriteTempAsync("Finance", "Transaction", doc.Id, extension, command.Content, ct);
        Result setAttachmentResult = doc.SetAttachment(pending.RelativePath, Path.GetFileName(command.FileName!), FileSignatures.ContentTypeFor(extension));
        if (setAttachmentResult.IsFailure)
        {
            return setAttachmentResult.Error;
        }


        bool saved = false;
        try
        {
            await db.SaveChangesAsync(ct);
            saved = true;
        }
        finally
        {
            if (saved)
            {
                fileStorage.Commit(pending);
            }
            else
            {
                await fileStorage.DeleteAsync(pending, ct);
            }
        }

        return Result.Success();
    }
}

/// <summary>Finance.Transactions.Create. Clears the Draft's attachment pointer; the file stays on disk (BR-007).</summary>
internal sealed class RemoveTransactionAttachmentHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser)
    : ICommandHandler<RemoveTransactionAttachmentCommand>
{
    public async Task<Result> HandleAsync(RemoveTransactionAttachmentCommand command, CancellationToken ct = default)
    {
        await TransactionLock.LockAsync(db, command.Id, ct);
        FinancialTransaction? doc = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == command.Id, ct);
        if (doc is null)
        {
            return Result.Failure(TransactionErrors.NotFound);
        }

        Result editable = AttachmentRules.CanEdit(doc, Guid.Parse(currentUser.UserId!));
        if (editable.IsFailure)
        {
            return editable;
        }

        if (doc.AttachmentPath is null)
        {
            return Result.Failure(TransactionErrors.AttachmentNotFound);
        }

        Result clearAttachmentResult = doc.ClearAttachment();
        if (clearAttachmentResult.IsFailure)
        {
            return clearAttachmentResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Transactions.View. The stored file of a document in scope (404 when there is none).</summary>
internal sealed class GetTransactionAttachmentHandler(FinanceDbContext db, IFundContext fundContext, IFileStorage fileStorage)
    : IQueryHandler<GetTransactionAttachmentQuery, TransactionAttachmentFile>
{
    public async Task<Result<TransactionAttachmentFile>> HandleAsync(GetTransactionAttachmentQuery query, CancellationToken ct = default)
    {
        var doc = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.Id == query.Id)
            .Select(t => new { t.AttachmentPath, t.AttachmentFileName, t.AttachmentContentType })
            .FirstOrDefaultAsync(ct);
        if (doc is null)
        {
            return Result.Failure<TransactionAttachmentFile>(TransactionErrors.NotFound);
        }

        if (doc.AttachmentPath is null)
        {
            return Result.Failure<TransactionAttachmentFile>(TransactionErrors.AttachmentNotFound);
        }

        return Result.Success(new TransactionAttachmentFile(
            doc.AttachmentFileName ?? "attachment", doc.AttachmentContentType ?? "application/octet-stream", fileStorage.ResolveFullPath(doc.AttachmentPath)));
    }
}

internal static class AttachmentRules
{
    public static Result CanEdit(FinancialTransaction doc, Guid caller)
    {
        if (doc.Status != TransactionStatus.Draft)
        {
            return Result.Failure(TransactionErrors.NotEditable);
        }

        return doc.CreatedBy == caller || doc.IsSystemGenerated ? Result.Success() : Result.Failure(TransactionErrors.NotCreator);
    }

    public static async Task<Result> ValidateAsync(FinanceDbContext db, string extension, byte[] content, CancellationToken ct)
    {
        if (content.Length == 0)
        {
            return Result.Failure(TransactionErrors.AttachmentEmpty);
        }

        string allowedRaw = await FinanceSettingsReader.GetStringAsync(db, FinanceSettingKeys.AttachmentAllowedExtensions, ".pdf,.jpg,.jpeg,.png", ct);
        string[] allowed = allowedRaw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (!allowed.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return Result.Failure(TransactionErrors.AttachmentExtension);
        }

        int maxMb = await FinanceSettingsReader.GetIntAsync(db, FinanceSettingKeys.AttachmentMaxMb, 10, ct);
        if (content.LongLength > maxMb * 1024L * 1024L)
        {
            return Result.Failure(TransactionErrors.AttachmentTooLarge);
        }

        return FileSignatures.Matches(extension, content) ? Result.Success() : Result.Failure(TransactionErrors.AttachmentContentMismatch);
    }
}
