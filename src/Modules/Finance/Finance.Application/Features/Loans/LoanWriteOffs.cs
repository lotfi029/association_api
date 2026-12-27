using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Files;
using Finance.Application.Features.Entries;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Finance.Domain.Entries;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Loans;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Loans;

// association_docs#140 - «إعفاء» on the loan itself, in one step. Before it a write-off was a Draft simple entry somebody else had
// to post; the records of those are in the same table (fin.copy_loan_write_offs).

internal sealed class WriteOffLoanValidator : AbstractValidator<WriteOffLoanCommand>
{
    public WriteOffLoanValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإعفاء مطلوب.").MaximumLength(500);
}

/// <summary>
/// Finance.Loans.WriteOff and Finance.Loans.Manage. §3.3: the loan must be Active with something remaining (409
/// <c>Loan.NotActive</c> - a second click finds it WrittenOff), with no pending collection (409
/// <c>Loan.HasPendingCollections</c>) and no write-off entry from before that still waits (409
/// <c>Loan.WriteOffDraftWaiting</c>). All that remains is written off, dated today: no movement of the loan is later than
/// that. Today must be after the last approved check of the loan's fund (409 <c>Finance.PeriodReconciled</c>), as for every other
/// record of a fund. The file is optional (D-4) and follows <see cref="AttachmentRules"/>.
/// </summary>
internal sealed class WriteOffLoanHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider, IFileStorage fileStorage)
    : ICommandHandler<WriteOffLoanCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(WriteOffLoanCommand command, CancellationToken ct = default)
    {
        LoanState? state = await LoanLedger.LockAsync(db, fundContext, command.LoanId, ct);
        if (state is null)
        {
            return Result.Failure<Guid>(LoanErrors.NotFound);
        }

        Loan loan = state.Loan;
        if (loan.Status != LoanStatus.Active || loan.Remaining <= 0)
        {
            return Result.Failure<Guid>(LoanErrors.NotActive);
        }

        if (await LoanLedger.PendingCollectionsAsync(db, fundContext, loan.Id, null, ct) > 0)
        {
            return Result.Failure<Guid>(LoanErrors.HasPendingCollections);
        }

        if (await LoanLedger.WriteOffDraftWaitingAsync(db, fundContext, loan.Id, ct))
        {
            return Result.Failure<Guid>(LoanErrors.WriteOffDraftWaiting);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result open = await EntryRules.DateRuleAsync(db, fundContext, timeProvider, loan.FundId, today, ct);
        if (open.IsFailure)
        {
            return Result.Failure<Guid>(open.Error);
        }

        PendingFileWrite? pending = null;
        LoanWriteOffFile? file = null;
        if (command.Attachment is { Length: > 0 } content)
        {
            string extension = Path.GetExtension(command.AttachmentFileName ?? string.Empty).ToLowerInvariant();
            Result valid = await AttachmentRules.ValidateAsync(db, extension, content, ct);
            if (valid.IsFailure)
            {
                return Result.Failure<Guid>(valid.Error);
            }

            PendingFileWrite written = await fileStorage.WriteTempAsync("Finance", "LoanWriteOff", loan.Id, extension, content, ct);
            pending = written;
            file = new LoanWriteOffFile(written.RelativePath, Path.GetFileName(command.AttachmentFileName!), FileSignatures.ContentTypeFor(extension));
        }

        bool saved = false;
        try
        {
            Result<LoanWriteOff> writeOff = LoanLedger.ApplyWriteOff(
                db, state, today, command.Reason.Trim(), file, Guid.Parse(currentUser.UserId!),
                timeProvider.GetUtcNow().UtcDateTime);
            if (writeOff.IsFailure)
            {
                return Result.Failure<Guid>(writeOff.Error);
            }

            await db.SaveChangesAsync(ct);
            saved = true;
            return Result.Success(writeOff.Value!.Id);
        }
        finally
        {
            if (pending is PendingFileWrite write)
            {
                if (saved)
                {
                    fileStorage.Commit(write);
                }
                else
                {
                    await fileStorage.DeleteAsync(write, ct);
                }
            }
        }
    }
}

internal sealed class ReverseLoanWriteOffValidator : AbstractValidator<ReverseLoanWriteOffCommand>
{
    public ReverseLoanWriteOffValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب العكس مطلوب.").MaximumLength(500);
}

/// <summary>
/// Finance.Loans.Manage, and Finance.Entries.Create or Free (who could reverse a write-off entry). Dated today; the loan is
/// what it was before the write-off. A checked period refuses it like the write-off itself. Already reversed → 409 <c>Loan.InvalidTransition</c>. A write-off that came from an
/// entry leaves that entry Reversed too, so «التسويات البسيطة» never shows it as standing. Lock order: the entry, then the loan.
/// </summary>
internal sealed class ReverseLoanWriteOffHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ReverseLoanWriteOffCommand>
{
    public async Task<Result> HandleAsync(ReverseLoanWriteOffCommand command, CancellationToken ct = default)
    {
        // The record never changes, so it is read before the locks to know the entry.
        var record = await db.LoanWriteOffs.AsNoTracking().ApplyFundScope(db, fundContext)
            .Where(w => w.Id == command.WriteOffId && w.LoanId == command.LoanId).Select(w => new { w.SourceEntryId }).FirstOrDefaultAsync(ct);
        if (record is null)
        {
            return Result.Failure(LoanErrors.WriteOffNotFound);
        }

        if (record.SourceEntryId is Guid lockId)
        {
            await EntryLock.LockAsync(db, [lockId], ct);
        }

        LoanState? state = await LoanLedger.LockAsync(db, fundContext, command.LoanId, ct);
        if (state is null)
        {
            return Result.Failure(LoanErrors.NotFound);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result open = await EntryRules.DateRuleAsync(db, fundContext, timeProvider, state.Loan.FundId, today, ct);
        if (open.IsFailure)
        {
            return open;
        }

        Result reversed = await LoanLedger.ReverseWriteOffAsync(
            db, fundContext, state, command.WriteOffId, today, command.Reason.Trim(),
            Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime, ct);
        if (reversed.IsFailure)
        {
            return reversed;
        }

        if (record.SourceEntryId is Guid entryId)
        {
            SimpleEntry entry = await db.SimpleEntries.ApplyFundScope(fundContext).FirstAsync(e => e.Id == entryId, ct);
            Result marked = entry.MarkReversed(null);
            if (marked.IsFailure)
            {
                return marked;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Loans.View: who sees the loan sees its file, like a document's (404 when there is none).</summary>
internal sealed class GetLoanWriteOffAttachmentHandler(FinanceDbContext db, IFundContext fundContext, IFileStorage fileStorage)
    : IQueryHandler<GetLoanWriteOffAttachmentQuery, LoanWriteOffAttachmentFile>
{
    public async Task<Result<LoanWriteOffAttachmentFile>> HandleAsync(GetLoanWriteOffAttachmentQuery query, CancellationToken ct = default)
    {
        var file = await db.LoanWriteOffs.AsNoTracking().ApplyFundScope(db, fundContext)
            .Where(w => w.Id == query.WriteOffId && w.LoanId == query.LoanId)
            .Select(w => new { w.AttachmentPath, w.AttachmentFileName, w.AttachmentContentType }).FirstOrDefaultAsync(ct);
        if (file is null)
        {
            return Result.Failure<LoanWriteOffAttachmentFile>(LoanErrors.WriteOffNotFound);
        }

        return file.AttachmentPath is null
            ? Result.Failure<LoanWriteOffAttachmentFile>(TransactionErrors.AttachmentNotFound)
            : Result.Success(new LoanWriteOffAttachmentFile(file.AttachmentFileName!, file.AttachmentContentType!, fileStorage.ResolveFullPath(file.AttachmentPath)));
    }
}

internal static class LoanWriteOffReads
{
    public static async Task<IReadOnlyList<LoanWriteOffItem>> ListAsync(
        FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees, Guid loanId, CancellationToken ct)
    {
        var rows = await db.LoanWriteOffs.AsNoTracking().ApplyFundScope(db, fundContext)
            .Where(w => w.LoanId == loanId)
            .OrderByDescending(w => w.WrittenOffAtUtc).ThenBy(w => w.Id)
            .Select(w => new { WriteOff = w, Reversal = db.LoanWriteOffReversals.FirstOrDefault(r => r.WriteOffId == w.Id) })
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        Guid[] people = [.. rows.SelectMany(r => new[] { r.WriteOff.WrittenOffBy, r.Reversal?.ReversedBy }).OfType<Guid>().Distinct()];
        var names = (await employees.GetAsync(people, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
        return [.. rows.Select(r => new LoanWriteOffItem(
            r.WriteOff.Id, r.WriteOff.Date, r.WriteOff.Amount, r.WriteOff.Reason, r.WriteOff.AttachmentPath is not null, r.WriteOff.AttachmentFileName,
            r.WriteOff.WrittenOffBy, names.GetValueOrDefault(r.WriteOff.WrittenOffBy, ""), r.WriteOff.WrittenOffAtUtc,
            r.Reversal is null
                ? null
                : new LoanWriteOffReversalItem(
                    r.Reversal.Date, r.Reversal.Reason, r.Reversal.ReversedBy, names.GetValueOrDefault(r.Reversal.ReversedBy, ""), r.Reversal.ReversedAtUtc)))];
    }
}
