using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using BuildingBlocks.Web.Files;
using Finance.Application.Features.Loans;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Entries;
using Finance.Domain.Entries;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Loans;
using Finance.Domain.Settings;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Entries;

// Rev. 2 L5 - simple entries «التسويات البسيطة» (§3.4, SR-6). An entry never writes MoneyLedger: approving it only changes
// its own status and open amount (and, for a loan's write-off, the loan). Fund scope is 404; maker-checker follows
// Finance.RequireDifferentApprover, except a loan's write-off, which always needs another person (A3, D-R2-3).

internal static class EntryInputRules
{
    public static void Rules<T>(AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, EntryInput>> entry)
    {
        v.RuleFor(entry).NotNull();
        v.RuleFor(entry).Must(e => e is null || e.Amount > 0 && e.Amount <= SimpleEntry.MaxAmount && e.Amount == Math.Round(e.Amount, 2))
            .WithMessage("المبلغ أكبر من صفر وحتى 100,000,000 وبقرشين على الأكثر.");
        v.RuleFor(entry).Must(e => e is null || !string.IsNullOrWhiteSpace(e.Description) && e.Description.Length <= 500)
            .WithMessage("الوصف مطلوب (حتى 500 حرف).");
        v.RuleFor(entry).Must(e => e is null || e.FundId != Guid.Empty || e.Template is "Retype" or "Forgive")
            .WithMessage("اختر الصندوق.");
        v.RuleFor(entry).Must(e => e is null || e.Template is not ("Forgive" or "Free") || !string.IsNullOrWhiteSpace(e.Reason))
            .WithMessage("السبب مطلوب للإعفاء والتسوية الحرة.");
        v.RuleFor(entry).Must(e => e is null || (e.Reason?.Length ?? 0) <= 500 && (e.Reference?.Length ?? 0) <= 100 && (e.PartyText?.Length ?? 0) <= 200)
            .WithMessage("السبب حتى 500 حرف، والمرجع حتى 100، واسم الطرف حتى 200.");
    }
}

internal sealed class CreateEntryValidator : AbstractValidator<CreateEntryCommand>
{
    public CreateEntryValidator() => EntryInputRules.Rules(this, c => c.Entry);
}

internal sealed class UpdateEntryValidator : AbstractValidator<UpdateEntryCommand>
{
    public UpdateEntryValidator() => EntryInputRules.Rules(this, c => c.Entry);
}

/// <summary>Finance.Entries.Create (E1-E4) / Finance.Entries.Free (E5, E6). A Draft, numbered <c>STL_</c> (K-6).</summary>
internal sealed class CreateEntryHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateEntryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateEntryCommand command, CancellationToken ct = default)
    {
        EntryInput input = command.Entry;
        if (input.Date > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure<Guid>(FinanceErrors.FutureDate);
        }

        Result<ResolvedEntry> resolved = await EntryRules.ResolveAsync(db, fundContext, currentUser, input, null, forLoanWriteOff: false, ct);
        if (resolved.IsFailure)
        {
            return Result.Failure<Guid>(resolved.Error);
        }

        ResolvedEntry r = resolved.Value!;
        string number = await DocumentNumbering.NextAsync(db, "stl", "STL", ct);
        Result<SimpleEntry> entryResult = SimpleEntry.Create(
            number, r.Template, input.Date, input.Amount, r.From, r.To, r.FromCategoryId, r.ToCategoryId, r.PartySupplierId, r.PartyText?.Trim(),
            r.FundId, r.RelatedTransactionId, r.SourceEntryId, loanId: null, input.Description.Trim(), input.Reason?.Trim(), input.Reference?.Trim(),
            Guid.Parse(currentUser.UserId!));
        if (entryResult.IsFailure)
        {
            return entryResult.Error;
        }

        SimpleEntry entry = entryResult.Value!;
        db.Add(entry);
        await db.SaveChangesAsync(ct);
        return Result.Success(entry.Id);
    }
}

/// <summary>Draft only (409 <c>Entry.NotEditable</c>), by its creator; the template never changes.</summary>
internal sealed class UpdateEntryHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdateEntryCommand>
{
    public async Task<Result> HandleAsync(UpdateEntryCommand command, CancellationToken ct = default)
    {
        await EntryLock.LockAsync(db, [command.Id], ct);
        SimpleEntry? entry = await db.SimpleEntries.ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (entry is null)
        {
            return Result.Failure(EntryErrors.NotFound);
        }

        if (entry.Status != EntryStatus.Draft || entry.LoanId is not null)
        {
            return Result.Failure(EntryErrors.NotEditable);
        }

        if (entry.CreatedBy != Guid.Parse(currentUser.UserId!))
        {
            return Result.Failure(TransactionErrors.NotCreator);
        }

        EntryInput input = command.Entry with { Template = entry.Template.ToString() };
        if (input.Date > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure(FinanceErrors.FutureDate);
        }

        Result<ResolvedEntry> resolved = await EntryRules.ResolveAsync(db, fundContext, currentUser, input, entry.Id, forLoanWriteOff: false, ct);
        if (resolved.IsFailure)
        {
            return resolved;
        }

        ResolvedEntry r = resolved.Value!;
        Result updateDraftResult = entry.UpdateDraft(input.Date, input.Amount, r.From, r.To, r.FromCategoryId, r.ToCategoryId, r.PartySupplierId, r.PartyText?.Trim(), r.FundId,
            r.RelatedTransactionId, r.SourceEntryId, input.Description.Trim(), input.Reason?.Trim(), input.Reference?.Trim());
        if (updateDraftResult.IsFailure)
        {
            return updateDraftResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Draft → Pending: the template re-checked, the attachment of E4/E5/E6 (409 <c>Entry.AttachmentRequired</c>),
/// the date rule (D-R2-14).</summary>
internal sealed class SubmitEntryHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SubmitEntryCommand>
{
    public async Task<Result> HandleAsync(SubmitEntryCommand command, CancellationToken ct = default)
    {
        await EntryLock.LockAsync(db, [command.Id], ct);
        SimpleEntry? entry = await db.SimpleEntries.ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (entry is null)
        {
            return Result.Failure(EntryErrors.NotFound);
        }

        if (entry.Status != EntryStatus.Draft)
        {
            return Result.Failure(EntryErrors.InvalidTransition);
        }

        Result check = await EntryWorkflow.RecheckAsync(db, fundContext, currentUser, timeProvider, entry, ct);
        if (check.IsFailure)
        {
            return check;
        }

        if (EntryRules.NeedsAttachment(entry) && entry.AttachmentPath is null)
        {
            return Result.Failure(EntryErrors.AttachmentRequired);
        }

        Result submitResult2 = entry.Submit(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        if (submitResult2.IsFailure)
        {
            return submitResult2.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class EntryWorkflow
{
    /// <summary>The template and the date rule again, against the entry as stored (submit and approval).</summary>
    public static async Task<Result> RecheckAsync(
        FinanceDbContext db, IFundContext fundContext, ICurrentUser user, TimeProvider timeProvider, SimpleEntry entry, CancellationToken ct, bool approving = false)
    {
        Result date = await EntryRules.DateRuleAsync(db, fundContext, timeProvider, entry.FundId, entry.Date, ct);
        if (date.IsFailure || entry.ReversalOfId is not null || entry.IsSystemGenerated)
        {
            return date;
        }

        var input = new EntryInput(
            entry.Template.ToString(), entry.Date, entry.Amount, entry.FundId, entry.FromPlace.ToString(), entry.ToPlace.ToString(), entry.FromCategoryId,
            entry.ToCategoryId, entry.PartySupplierId, entry.PartyText, entry.RelatedTransactionId, entry.SourceEntryId, entry.Description, entry.Reason, entry.Reference);
        Result<ResolvedEntry> resolved = await EntryRules.ResolveAsync(db, fundContext, user, input, entry.Id, forLoanWriteOff: entry.LoanId is not null, ct, skipPermission: approving);
        return resolved.IsFailure ? Result.Failure(resolved.Error) : Result.Success();
    }
}

/// <summary>
/// Finance.Entries.Approve. Pending → Approved, under the row locks (plan §6: entry → loan, nothing else; an entry and the
/// entry it reverses or forgives are locked together, by id). Maker-checker per the setting - a loan's write-off always
/// (A3). Then by kind:
/// <list type="bullet">
/// <item>a loan's write-off (§3.3): no pending collection, T unchanged since the request (409 <c>Loan.WriteOffStale</c>),
/// then the loan is WrittenOff;</item>
/// <item>an E5 on an OwedToUs entry: the forgiven part leaves the source's open amount;</item>
/// <item>a mirror: the original becomes Reversed (409 <c>Entry.HasSettlements</c> while it has settlements) and a loan's
/// write-off or a forgiven source is restored;</item>
/// <item>otherwise: approved, and a WeOwe / OwedToUs entry opens its full amount.</item>
/// </list>
/// </summary>
internal sealed class ApproveEntryHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ApproveEntryCommand>
{
    public async Task<Result> HandleAsync(ApproveEntryCommand command, CancellationToken ct = default)
    {
        var refs = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext).Where(e => e.Id == command.Id)
            .Select(e => new { e.ReversalOfId, e.SourceEntryId }).FirstOrDefaultAsync(ct);
        if (refs is null)
        {
            return Result.Failure(EntryErrors.NotFound);
        }

        Guid? originalSource = refs.ReversalOfId is Guid o
            ? await db.SimpleEntries.AsNoTracking().Where(e => e.Id == o).Select(e => e.SourceEntryId).FirstOrDefaultAsync(ct)
            : null;
        await EntryLock.LockAsync(db, [.. new[] { command.Id, refs.ReversalOfId, refs.SourceEntryId, originalSource }.OfType<Guid>()], ct);

        SimpleEntry? entry = await db.SimpleEntries.ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (entry is null)
        {
            return Result.Failure(EntryErrors.NotFound);
        }

        if (entry.Status != EntryStatus.Pending)
        {
            return Result.Failure(EntryErrors.InvalidTransition);
        }

        var approver = Guid.Parse(currentUser.UserId!);
        bool loanWriteOff = entry.Template == EntryTemplate.Forgive && entry.LoanId is not null && entry.ReversalOfId is null;
        if ((entry.CreatedBy ?? entry.SubmittedBy) == approver
            && (loanWriteOff || await FinanceSettingsReader.GetBoolAsync(db, FinanceSettingKeys.RequireDifferentApprover, false, ct)))
        {
            return Result.Failure(EntryErrors.SelfApproval);
        }

        Result recheck = await EntryWorkflow.RecheckAsync(db, fundContext, currentUser, timeProvider, entry, ct, approving: true);
        if (recheck.IsFailure)
        {
            return recheck;
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        if (entry.ReversalOfId is Guid originalId)
        {
            SimpleEntry original = await db.SimpleEntries.FirstAsync(e => e.Id == originalId, ct);
            if (original.Status != EntryStatus.Approved)
            {
                return Result.Failure(EntryErrors.InvalidTransition);
            }

            if (original.OpenAmount is decimal open && open != original.Amount)
            {
                return Result.Failure(EntryErrors.HasSettlements);
            }

            if (original.Template == EntryTemplate.Forgive && original.LoanId is Guid loanId)
            {
                LoanState? loan = await LoanLedger.LockAsync(db, fundContext, loanId, ct);
                if (loan is null || loan.Loan.Status != LoanStatus.WrittenOff)
                {
                    return Result.Failure(LoanErrors.InvalidTransition);
                }

                Result undoWriteOffResult = loan.Loan.UndoWriteOff();
                if (undoWriteOffResult.IsFailure)
                {
                    return undoWriteOffResult.Error;
                }

            }
            else if (original.Template == EntryTemplate.Forgive && original.SourceEntryId is Guid sourceId)
            {
                SimpleEntry source = await db.SimpleEntries.FirstAsync(e => e.Id == sourceId, ct);
                Result unsettleResult = source.Unsettle(original.Amount);
                if (unsettleResult.IsFailure)
                {
                    return unsettleResult.Error;
                }

            }

            Result markReversedResult = original.MarkReversed(entry.Id);
            if (markReversedResult.IsFailure)
            {
                return markReversedResult.Error;
            }

        }
        else if (loanWriteOff)
        {
            LoanState? loan = await LoanLedger.LockAsync(db, fundContext, entry.LoanId!.Value, ct);
            if (loan is null)
            {
                return Result.Failure(LoanErrors.NotFound);
            }

            if (await LoanLedger.PendingCollectionsAsync(db, fundContext, loan.Loan.Id, null, ct) > 0)
            {
                return Result.Failure(LoanErrors.HasPendingCollections);
            }

            if (loan.Loan.Status != LoanStatus.Active || loan.Loan.Remaining != entry.Amount)
            {
                return Result.Failure(LoanErrors.WriteOffStale);
            }

            Result writeOffResult = loan.Loan.WriteOff(entry.Amount);
            if (writeOffResult.IsFailure)
            {
                return writeOffResult.Error;
            }

        }
        else if (entry.Template == EntryTemplate.Forgive && entry.SourceEntryId is Guid sourceId)
        {
            SimpleEntry source = await db.SimpleEntries.FirstAsync(e => e.Id == sourceId, ct);
            if (source.OpenAmount is not decimal open || entry.Amount > open)
            {
                return Result.Failure(EntryErrors.OverSettled);
            }

            Result forgiveResult = source.Forgive(entry.Amount);
            if (forgiveResult.IsFailure)
            {
                return forgiveResult.Error;
            }

        }

        Result approveResult = entry.Approve(approver, now);
        if (approveResult.IsFailure)
        {
            return approveResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class RejectEntryValidator : AbstractValidator<RejectEntryCommand>
{
    public RejectEntryValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الرفض مطلوب.").MaximumLength(500);
}

internal sealed class RejectEntryHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<RejectEntryCommand>
{
    public async Task<Result> HandleAsync(RejectEntryCommand command, CancellationToken ct = default)
    {
        await EntryLock.LockAsync(db, [command.Id], ct);
        SimpleEntry? entry = await db.SimpleEntries.ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (entry is null)
        {
            return Result.Failure(EntryErrors.NotFound);
        }

        if (entry.Status != EntryStatus.Pending)
        {
            return Result.Failure(EntryErrors.InvalidTransition);
        }

        Result rejectResult = entry.Reject(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime, command.Reason.Trim());
        if (rejectResult.IsFailure)
        {
            return rejectResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Draft or Pending → Cancelled, by its creator or an <c>Entries.Approve</c> holder. A payroll entry is cancelled
/// only by its posting (409).</summary>
internal sealed class CancelEntryHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelEntryCommand>
{
    public async Task<Result> HandleAsync(CancelEntryCommand command, CancellationToken ct = default)
    {
        await EntryLock.LockAsync(db, [command.Id], ct);
        SimpleEntry? entry = await db.SimpleEntries.ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (entry is null)
        {
            return Result.Failure(EntryErrors.NotFound);
        }

        if (entry.Status is not (EntryStatus.Draft or EntryStatus.Pending) || entry.IsSystemGenerated)
        {
            return Result.Failure(EntryErrors.InvalidTransition);
        }

        var caller = Guid.Parse(currentUser.UserId!);
        if (entry.CreatedBy != caller && !currentUser.HasPermission(FinancePermissions.Entries.Approve))
        {
            return Result.Failure(TransactionErrors.NotCreator);
        }

        Result cancelResult = entry.Cancel(caller, timeProvider.GetUtcNow().UtcDateTime);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ReverseEntryValidator : AbstractValidator<ReverseEntryCommand>
{
    public ReverseEntryValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب العكس مطلوب.").MaximumLength(500);
}

/// <summary>A correction is the mirror entry (§3.4 Reverse): From/To swapped, dated today, Pending. An entry with
/// settlements is refused at once (409 <c>Entry.HasSettlements</c>) and again at approval; a payroll entry is reversed by
/// its posting only; E5/E6 need <c>Entries.Free</c>.</summary>
internal sealed class ReverseEntryHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ReverseEntryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(ReverseEntryCommand command, CancellationToken ct = default)
    {
        await EntryLock.LockAsync(db, [command.Id], ct);
        SimpleEntry? entry = await db.SimpleEntries.ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (entry is null)
        {
            return Result.Failure<Guid>(EntryErrors.NotFound);
        }

        if (entry.Status != EntryStatus.Approved || entry.ReversalOfId is not null || entry.IsSystemGenerated)
        {
            return Result.Failure<Guid>(EntryErrors.InvalidTransition);
        }

        if (entry.Template is EntryTemplate.Forgive or EntryTemplate.Free && entry.LoanId is null && !currentUser.HasPermission(FinancePermissions.Entries.Free))
        {
            return Result.Failure<Guid>(EntryErrors.NotPermitted);
        }

        if (entry.OpenAmount is decimal open && open != entry.Amount)
        {
            return Result.Failure<Guid>(EntryErrors.HasSettlements);
        }

        if (await db.SimpleEntries.AnyAsync(e => e.ReversalOfId == entry.Id && e.Status != EntryStatus.Rejected && e.Status != EntryStatus.Cancelled, ct))
        {
            return Result.Failure<Guid>(EntryErrors.InvalidTransition);
        }

        string number = await DocumentNumbering.NextAsync(db, "stl", "STL", ct);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        Result<SimpleEntry> mirrorResult = SimpleEntry.MirrorOf(number, entry, OrganizationCalendar.Today(timeProvider), command.Reason.Trim(), Guid.Parse(currentUser.UserId!), now);
        if (mirrorResult.IsFailure)
        {
            return mirrorResult.Error;
        }

        SimpleEntry mirror = mirrorResult.Value!;
        db.Add(mirror);
        await db.SaveChangesAsync(ct);
        return Result.Success(mirror.Id);
    }
}

/// <summary>SR-6.5: the effect sentence of a draft, before it is saved.</summary>
internal sealed class PreviewEntryHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers)
    : IQueryHandler<PreviewEntryQuery, EntryPreview>
{
    public async Task<Result<EntryPreview>> HandleAsync(PreviewEntryQuery query, CancellationToken ct = default)
    {
        Result<ResolvedEntry> resolved = await EntryRules.ResolveAsync(db, fundContext, currentUser, query.Entry, null, forLoanWriteOff: false, ct);
        if (resolved.IsFailure)
        {
            return Result.Failure<EntryPreview>(resolved.Error);
        }

        ResolvedEntry r = resolved.Value!;
        return Result.Success(new EntryPreview(await EntryRules.SentenceAsync(
            db, suppliers, r.From, r.To, r.FromCategoryId, r.ToCategoryId, r.PartySupplierId, r.PartyText, r.FundId, query.Entry.Amount, ct)));
    }
}

internal sealed class GetEntriesValidator : AbstractValidator<GetEntriesQuery>
{
    public GetEntriesValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q.Template).Must(t => t is null || EnumInput.TryParseDefined(t, out EntryTemplate _)).WithMessage("القالب غير معروف.");
        RuleFor(q => q.Status).Must(t => t is null || EnumInput.TryParseDefined(t, out EntryStatus _)).WithMessage("الحالة غير معروفة.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).OverridePropertyName("From").WithMessage("تاريخ البداية بعد تاريخ النهاية.");
    }
}

/// <summary>Finance.Entries.View: the register, in the caller's funds, newest first.</summary>
internal sealed class GetEntriesHandler(FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers) : IQueryHandler<GetEntriesQuery, IReadOnlyList<EntryItem>>
{
    public async Task<Result<IReadOnlyList<EntryItem>>> HandleAsync(GetEntriesQuery query, CancellationToken ct = default)
    {
        EntryTemplate? template = query.Template is not null && EnumInput.TryParseDefined(query.Template, out EntryTemplate t) ? t : null;
        EntryStatus? status = query.Status is not null && EnumInput.TryParseDefined(query.Status, out EntryStatus s) ? s : null;
        IQueryable<SimpleEntry> entries = db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => template == null || e.Template == template)
            .Where(e => status == null || e.Status == status)
            .Where(e => query.FundId == null || e.FundId == query.FundId)
            .Where(e => query.From == null || e.Date >= query.From)
            .Where(e => query.To == null || e.Date <= query.To)
            .OrderByDescending(e => e.Date).ThenByDescending(e => e.Number);
        List<SimpleEntry> rows = query.Export ? await entries.ToListAsync(ct) : [.. await entries.ToPagedListAsync(query.Page, query.PageSize, ct)];
        IReadOnlyList<EntryItem> items = await EntryReads.MapAsync(db, suppliers, rows, ct);
        int total = query.Export || query.Page is null ? items.Count : await entries.CountAsync(ct);
        return Result.Success<IReadOnlyList<EntryItem>>(new PagedList<EntryItem>(items, total));
    }
}

internal sealed class GetEntryHandler(FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers) : IQueryHandler<GetEntryQuery, EntryItem>
{
    public async Task<Result<EntryItem>> HandleAsync(GetEntryQuery query, CancellationToken ct = default)
    {
        SimpleEntry? entry = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == query.Id, ct);
        return entry is null ? Result.Failure<EntryItem>(EntryErrors.NotFound) : Result.Success((await EntryReads.MapAsync(db, suppliers, [entry], ct))[0]);
    }
}

internal sealed class GetOpenAmountsValidator : AbstractValidator<GetOpenAmountsQuery>
{
    public GetOpenAmountsValidator() => RuleFor(q => q.Side).Must(s => s is "weOwe" or "owedToUs").WithMessage("الجانب weOwe أو owedToUs.");
}

/// <summary>Finance.Entries.View. SR-6.8: approved WeOwe / OwedToUs entries with something still open.</summary>
internal sealed class GetOpenAmountsHandler(FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers)
    : IQueryHandler<GetOpenAmountsQuery, IReadOnlyList<OpenAmountItem>>
{
    public async Task<Result<IReadOnlyList<OpenAmountItem>>> HandleAsync(GetOpenAmountsQuery query, CancellationToken ct = default)
    {
        bool weOwe = query.Side == "weOwe";
        List<SimpleEntry> rows = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.Status == EntryStatus.Approved && e.OpenAmount > 0 && (query.FundId == null || e.FundId == query.FundId)
                && (weOwe ? e.FromPlace == EntryPlace.WeOwe : e.ToPlace == EntryPlace.OwedToUs))
            .OrderBy(e => e.Date).ThenBy(e => e.Number)
            .ToListAsync(ct);
        IReadOnlyList<EntryItem> items = await EntryReads.MapAsync(db, suppliers, rows, ct);
        return Result.Success<IReadOnlyList<OpenAmountItem>>([.. items.Select(i => new OpenAmountItem(
            i.Id, i.Number, i.Template, i.Date, i.PartySupplierId, i.PartyName ?? "", i.Amount, i.OpenAmount ?? 0, i.FundId, i.FundNameAr, i.Description,
            i.PayrollPostingId, i.LoanId))]);
    }
}

internal static class EntryReads
{
    public static async Task<IReadOnlyList<EntryItem>> MapAsync(FinanceDbContext db, ISupplierDirectory suppliers, IReadOnlyList<SimpleEntry> rows, CancellationToken ct)
    {
        Guid[] categoryIds = [.. rows.SelectMany(e => new[] { e.FromCategoryId, e.ToCategoryId }).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> categories = await db.TransactionCategories.AsNoTracking().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.NameAr, ct);
        Guid[] fundIds = [.. rows.Select(e => e.FundId).Distinct()];
        Dictionary<Guid, string> funds = await db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
        Guid[] supplierIds = [.. rows.Select(e => e.PartySupplierId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> names = supplierIds.Length == 0 ? [] : (await suppliers.GetAsync(supplierIds, ct)).ToDictionary(s => s.Id, s => s.NameAr);
        var result = new List<EntryItem>(rows.Count);
        foreach (SimpleEntry e in rows)
        {
            string? party = e.PartySupplierId is Guid sid && names.TryGetValue(sid, out string? n) ? n : e.PartyText;
            string sentence = EntryRules.Sentence(
                e.FromPlace, e.ToPlace, e.FromCategoryId is Guid fc0 ? categories.GetValueOrDefault(fc0) : null,
                e.ToCategoryId is Guid tc0 ? categories.GetValueOrDefault(tc0) : null, party ?? "", funds.GetValueOrDefault(e.FundId, ""), e.Amount);
            result.Add(new EntryItem(
                e.Id, e.Number, e.Template.ToString(), e.Date, e.Amount, e.FromPlace.ToString(), e.ToPlace.ToString(), e.FromCategoryId,
                e.FromCategoryId is Guid fc ? categories.GetValueOrDefault(fc) : null, e.ToCategoryId, e.ToCategoryId is Guid tc ? categories.GetValueOrDefault(tc) : null,
                e.PartySupplierId, party, e.FundId, funds.GetValueOrDefault(e.FundId, ""), e.RelatedTransactionId, e.SourceEntryId, e.LoanId, e.PayrollPostingId,
                e.OpenAmount, e.Description, e.Reason, e.Reference, e.Status.ToString(), e.ReversalOfId, e.ReversedByEntryId, e.IsSystemGenerated,
                e.AttachmentPath is not null, e.AttachmentFileName, e.CreatedBy, e.ApprovedBy, e.ApprovedAtUtc, e.RejectReason, sentence));
        }

        return result;
    }
}

// ---------------- attachments (D-FIN-23 rules, the transaction attachment shape) ----------------

internal sealed class UploadEntryAttachmentHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, IFileStorage fileStorage)
    : ICommandHandler<UploadEntryAttachmentCommand>
{
    public async Task<Result> HandleAsync(UploadEntryAttachmentCommand command, CancellationToken ct = default)
    {
        await EntryLock.LockAsync(db, [command.Id], ct);
        SimpleEntry? entry = await db.SimpleEntries.ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (entry is null)
        {
            return Result.Failure(EntryErrors.NotFound);
        }

        if (entry.Status != EntryStatus.Draft)
        {
            return Result.Failure(EntryErrors.NotEditable);
        }

        if (entry.CreatedBy != Guid.Parse(currentUser.UserId!))
        {
            return Result.Failure(TransactionErrors.NotCreator);
        }

        string extension = Path.GetExtension(command.FileName ?? string.Empty).ToLowerInvariant();
        Result valid = await AttachmentRules.ValidateAsync(db, extension, command.Content, ct);
        if (valid.IsFailure)
        {
            return valid;
        }

        PendingFileWrite pending = await fileStorage.WriteTempAsync("Finance", "Entry", entry.Id, extension, command.Content, ct);
        Result setAttachmentResult2 = entry.SetAttachment(pending.RelativePath, Path.GetFileName(command.FileName!), FileSignatures.ContentTypeFor(extension));
        if (setAttachmentResult2.IsFailure)
        {
            return setAttachmentResult2.Error;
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

internal sealed class RemoveEntryAttachmentHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser) : ICommandHandler<RemoveEntryAttachmentCommand>
{
    public async Task<Result> HandleAsync(RemoveEntryAttachmentCommand command, CancellationToken ct = default)
    {
        await EntryLock.LockAsync(db, [command.Id], ct);
        SimpleEntry? entry = await db.SimpleEntries.ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (entry is null)
        {
            return Result.Failure(EntryErrors.NotFound);
        }

        if (entry.Status != EntryStatus.Draft || entry.CreatedBy != Guid.Parse(currentUser.UserId!))
        {
            return Result.Failure(EntryErrors.NotEditable);
        }

        Result clearAttachmentResult = entry.ClearAttachment();
        if (clearAttachmentResult.IsFailure)
        {
            return clearAttachmentResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetEntryAttachmentHandler(FinanceDbContext db, IFundContext fundContext, IFileStorage fileStorage) : IQueryHandler<GetEntryAttachmentQuery, EntryAttachmentFile>
{
    public async Task<Result<EntryAttachmentFile>> HandleAsync(GetEntryAttachmentQuery query, CancellationToken ct = default)
    {
        var entry = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext).Where(e => e.Id == query.Id)
            .Select(e => new { e.AttachmentPath, e.AttachmentFileName, e.AttachmentContentType }).FirstOrDefaultAsync(ct);
        return entry?.AttachmentPath is null
            ? Result.Failure<EntryAttachmentFile>(EntryErrors.NotFound)
            : Result.Success(new EntryAttachmentFile(entry.AttachmentFileName ?? "attachment", entry.AttachmentContentType ?? "application/octet-stream",
                fileStorage.ResolveFullPath(entry.AttachmentPath)));
    }
}

// ---------------- §3.3: a loan's write-off ----------------

internal sealed class RequestLoanWriteOffValidator : AbstractValidator<RequestLoanWriteOffCommand>
{
    public RequestLoanWriteOffValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإعفاء مطلوب.").MaximumLength(500);
}

/// <summary>
/// Finance.Loans.WriteOff. §3.3: the loan must be Active with something remaining and no pending collection (409
/// <c>Loan.HasPendingCollections</c>). An E5 entry is created Pending: Loans → «إعفاءات وديون معدومة», amount = T, the
/// loan fund; approving it needs another person (A3). The attachment is optional (D-4).
/// </summary>
internal sealed class RequestLoanWriteOffHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider, IFileStorage fileStorage)
    : ICommandHandler<RequestLoanWriteOffCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(RequestLoanWriteOffCommand command, CancellationToken ct = default)
    {
        Loan? loan = await db.Loans.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(l => l.Id == command.LoanId, ct);
        if (loan is null)
        {
            return Result.Failure<Guid>(LoanErrors.NotFound);
        }

        if (loan.Status != LoanStatus.Active || loan.Remaining <= 0)
        {
            return Result.Failure<Guid>(LoanErrors.NotActive);
        }

        if (await LoanLedger.PendingCollectionsAsync(db, fundContext, loan.Id, null, ct) > 0)
        {
            return Result.Failure<Guid>(LoanErrors.HasPendingCollections);
        }

        if (await db.SimpleEntries.ApplyFundScope(fundContext).AnyAsync(e => e.LoanId == loan.Id && e.Status == EntryStatus.Pending && e.ReversalOfId == null, ct))
        {
            return Result.Failure<Guid>(EntryErrors.InvalidTransition);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result date = await EntryRules.DateRuleAsync(db, fundContext, timeProvider, loan.FundId, today, ct);
        if (date.IsFailure)
        {
            return Result.Failure<Guid>(date.Error);
        }

        string borrower = await db.Borrowers.Where(b => b.Id == loan.BorrowerId).Select(b => b.FullName + " - " + b.NationalId).FirstAsync(ct);
        string number = await DocumentNumbering.NextAsync(db, "stl", "STL", ct);
        var creator = Guid.Parse(currentUser.UserId!);
        Result<SimpleEntry> entryResult = SimpleEntry.Create(
            number, EntryTemplate.Forgive, today, loan.Remaining, EntryPlace.Loans, EntryPlace.ExpenseType, null,
            await EntryRules.WriteOffCategoryAsync(db, ct), null, borrower, loan.FundId, null, null, loan.Id, $"إعفاء من المتبقي على {loan.Number}",
            command.Reason.Trim(), loan.Number, creator);
        if (entryResult.IsFailure)
        {
            return entryResult.Error;
        }

        SimpleEntry entry = entryResult.Value!;
        if (command.Attachment is { Length: > 0 } content)
        {
            string extension = Path.GetExtension(command.AttachmentFileName ?? string.Empty).ToLowerInvariant();
            Result valid = await AttachmentRules.ValidateAsync(db, extension, content, ct);
            if (valid.IsFailure)
            {
                return Result.Failure<Guid>(valid.Error);
            }

            PendingFileWrite pending = await fileStorage.WriteTempAsync("Finance", "Entry", entry.Id, extension, content, ct);
            Result setAttachmentResult = entry.SetAttachment(pending.RelativePath, Path.GetFileName(command.AttachmentFileName!), FileSignatures.ContentTypeFor(extension));
            if (setAttachmentResult.IsFailure)
            {
                return setAttachmentResult.Error;
            }

            fileStorage.Commit(pending);
        }

        Result submitResult = entry.Submit(creator, timeProvider.GetUtcNow().UtcDateTime);
        if (submitResult.IsFailure)
        {
            return submitResult.Error;
        }

        db.Add(entry);
        await db.SaveChangesAsync(ct);
        return Result.Success(entry.Id);
    }
}
