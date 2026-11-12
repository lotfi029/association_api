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

/// <summary>Shared by every need write: the need's derived status/costs (H3) and the family's totals (F8), after a flush
/// (the lines are read back from the database).</summary>
internal static class NeedWrites
{
    public static async Task RecomputeAsync(BeneficiariesDbContext db, Need need, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        List<NeedLine> lines = await db.NeedLines.Where(l => l.NeedId == need.Id).ToListAsync(ct);
        need.Recompute(lines);
        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, need.FamilyId, ct);
    }

    /// <summary>Loads a line with its need for a write: 404 when missing or (without Health) sensitive. Takes the family key
    /// first (family → person order).</summary>
    public static async Task<Result<(NeedLine Line, Need Need)>> LoadLineAsync(BeneficiariesDbContext db, Guid lineId, bool health, CancellationToken ct)
    {
        Guid? familyId = await (from l in db.NeedLines join n in db.Needs on l.NeedId equals n.Id where l.Id == lineId select (Guid?)n.FamilyId).FirstOrDefaultAsync(ct);
        if (familyId is null)
        {
            return Result.Failure<(NeedLine, Need)>(CaseDataErrors.NeedLineNotFound);
        }

        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(familyId.Value)], ct);
        NeedLine? line = await db.NeedLines.FirstOrDefaultAsync(l => l.Id == lineId, ct);
        Need? need = line is null ? null : await db.Needs.FirstOrDefaultAsync(n => n.Id == line.NeedId, ct);
        if (need is not null && need.FamilyId != familyId)
        {
            // FC-FIX-1: a move committed between the unlocked read and the key - take the new family's key too.
            await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(need.FamilyId)], ct);
            await db.Entry(need).ReloadAsync(ct);
            await db.Entry(line!).ReloadAsync(ct);
        }

        if (line is null || need is null || !health && await SensitiveNeeds.NeedIds(db).ContainsAsync(need.Id, ct))
        {
            return Result.Failure<(NeedLine, Need)>(CaseDataErrors.NeedLineNotFound);
        }

        return (line, need);
    }

    public static async Task<Result<Need>> LoadNeedAsync(BeneficiariesDbContext db, Guid needId, bool health, CancellationToken ct)
    {
        Guid? familyId = await db.Needs.Where(n => n.Id == needId).Select(n => (Guid?)n.FamilyId).FirstOrDefaultAsync(ct);
        if (familyId is null)
        {
            return Result.Failure<Need>(CaseDataErrors.NeedNotFound);
        }

        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(familyId.Value)], ct);
        Need? need = await db.Needs.FirstOrDefaultAsync(n => n.Id == needId, ct);
        if (need is not null && need.FamilyId != familyId)
        {
            // FC-FIX-1: moved between the unlocked read and the key.
            await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(need.FamilyId)], ct);
            await db.Entry(need).ReloadAsync(ct);
        }

        return need is null || !health && await SensitiveNeeds.NeedIds(db).ContainsAsync(need.Id, ct)
            ? Result.Failure<Need>(CaseDataErrors.NeedNotFound)
            : need;
    }

    /// <summary>The line's category: a SELECTABLE, active node under the root (H2; the root itself if it is selectable).</summary>
    public static Result CheckCategory(NeedTreeIndex tree, Guid rootId, Guid categoryId, Guid? current)
    {
        if (!tree.ById.TryGetValue(categoryId, out NeedCategory? c) || !c.IsSelectable || !tree.IsUnder(c, rootId))
        {
            return Result.Failure(CaseDataErrors.NeedCategoryNotSelectable);
        }

        return !c.IsActive && categoryId != current ? Result.Failure(CaseDataErrors.NeedCategoryInactive) : Result.Success();
    }

    public static Result<(decimal Qty, decimal Cost, NeedFrequency Freq, NeedPriority Prio)> Values(
        NeedCategory category, decimal? quantity, decimal? unitCost, string? frequency, string? priority)
    {
        if (!NeedEnums.TryParse(frequency, NeedFrequency.OneTime, out NeedFrequency f) || !NeedEnums.TryParse(priority, NeedPriority.Normal, out NeedPriority p))
        {
            return Result.Failure<(decimal, decimal, NeedFrequency, NeedPriority)>(CaseDataErrors.EnumInvalid);
        }

        return (quantity ?? 1m, unitCost ?? category.DefaultUnitCost ?? 0m, f, p);
    }
}

internal sealed class NeedLineInputValidator : AbstractValidator<AddNeedLineCommand>
{
    public NeedLineInputValidator()
    {
        RuleFor(c => c.Line).NotNull();
        RuleFor(c => c.Line.RootId).NotEmpty().WithMessage("اختر التصنيف الرئيسي.").When(c => c.Line is not null);
        RuleFor(c => c.Line.CategoryId).NotEmpty().WithMessage("اختر البند.").When(c => c.Line is not null);
        RuleFor(c => c.Line.Description).MaximumLength(NeedLine.DescriptionMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.Quantity).GreaterThan(0).LessThanOrEqualTo(100_000).PrecisionScale(10, 2, true).When(c => c.Line?.Quantity is not null)
            .WithMessage("الكمية رقم موجب بخانتين عشريتين على الأكثر.");
        RuleFor(c => c.Line.UnitCost).GreaterThanOrEqualTo(0).LessThanOrEqualTo(10_000_000).PrecisionScale(12, 2, true).When(c => c.Line?.UnitCost is not null)
            .WithMessage("تكلفة الوحدة رقم موجب بخانتين عشريتين على الأكثر.");
        RuleFor(c => c.Line.Unit).MaximumLength(NeedLine.UnitMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.ProviderOrPlace).MaximumLength(NeedLine.ProviderMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.Notes).MaximumLength(NeedLine.NotesMax).When(c => c.Line is not null);
    }
}

/// <summary>Inventory.Beneficiaries.Update. <c>POST /api/families/{id}/need-lines</c> (H2/H4): the root (level 1, active),
/// a selectable node under it, the target rule (Family: no person; Beneficiary: a person; Either: optional), the person an
/// active member, the root's minimum age and social statuses (N5: marriage from 16, singles). The line joins the open need
/// of (family, person, root) or opens one (<c>NED_</c>), all under the family key so two adds can't open two needs.</summary>
internal sealed class AddNeedLineHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<AddNeedLineCommand, AddNeedLineResult>
{
    public async Task<Result<AddNeedLineResult>> HandleAsync(AddNeedLineCommand command, CancellationToken ct = default)
    {
        NeedLineInput input = command.Line;
        bool health = currentUser.HasHealth();
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        var family = await db.Families.Where(f => f.Id == command.FamilyId).Select(f => new { f.MergedIntoId }).FirstOrDefaultAsync(ct);
        if (family is null)
        {
            return Result.Failure<AddNeedLineResult>(FamilyErrors.NotFound);
        }

        if (family.MergedIntoId is not null)
        {
            return Result.Failure<AddNeedLineResult>(FamilyErrors.AlreadyMerged);
        }

        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        if (!tree.ById.TryGetValue(input.RootId, out NeedCategory? root) || root.Level != 1)
        {
            return Result.Failure<AddNeedLineResult>(CaseDataErrors.NeedRootRequired);
        }

        if (root.IsSensitive && !health)
        {
            // FC-FIX-2 (R-M6, ERD rule 13): a sensitive root answers like an unknown one - the answer never says it is medical.
            return Result.Failure<AddNeedLineResult>(CaseDataErrors.NeedRootRequired);
        }

        if (!root.IsActive)
        {
            return Result.Failure<AddNeedLineResult>(CaseDataErrors.NeedCategoryInactive);
        }

        Result category = NeedWrites.CheckCategory(tree, root.Id, input.CategoryId, null);
        if (category.IsFailure)
        {
            return Result.Failure<AddNeedLineResult>(category.Error);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result target = await CheckTargetAsync(root, command.FamilyId, input.BeneficiaryId, today, ct);
        if (target.IsFailure)
        {
            return Result.Failure<AddNeedLineResult>(target.Error);
        }

        Result<(decimal Qty, decimal Cost, NeedFrequency Freq, NeedPriority Prio)> values =
            NeedWrites.Values(tree.ById[input.CategoryId], input.Quantity, input.UnitCost, input.Frequency, input.Priority);
        if (values.IsFailure || !NeedEnums.TryParse(input.Status, NeedLineStatus.Open, out NeedLineStatus status))
        {
            return Result.Failure<AddNeedLineResult>(CaseDataErrors.EnumInvalid);
        }

        if (status is not (NeedLineStatus.Open or NeedLineStatus.Waiting))
        {
            // FC-FIX-2 (R-M1, the prototype): a new line is Open or «انتظار (غير متاح حاليًا)»; Cancelled and Fulfilled
            // are reached through the status change, with their reason.
            return Result.Failure<AddNeedLineResult>(CaseDataErrors.NeedLineMustStartOpen);
        }

        Need? need = await db.Needs.FirstOrDefaultAsync(
            n => n.FamilyId == command.FamilyId && n.BeneficiaryId == input.BeneficiaryId && n.CategoryId == root.Id
                && NeedStatuses.Open.Contains(n.Status), ct);
        bool created = need is null;
        if (need is null)
        {
            string number = await DocumentNumbering.NextAsync(db, "need_number_seq", "NED", 6, ct);
            need = Need.Create(number, command.FamilyId, input.BeneficiaryId, root.Id, values.Value.Prio, today);
            db.Needs.Add(need);
        }

        var line = NeedLine.Create(need.Id, input.CategoryId, today);
        Result updated2 = line.Update(input.CategoryId, input.Description, values.Value.Qty, input.Unit ?? tree.ById[input.CategoryId].DefaultUnit, values.Value.Cost,
            values.Value.Freq, input.StartDate, input.NeededBy, input.ProviderOrPlace, values.Value.Prio, input.Notes);
        if (updated2.IsFailure)
        {
            return updated2.Error;
        }

        if (status == NeedLineStatus.Waiting)
        {
            // FC-FIX-2 (R-M1): the prototype's add as Waiting - the reason «غير متاح حاليًا», and the waiting prompt's two marks.
            line.ChangeStatus(NeedLineStatus.Waiting, today, NeedWaiting.AddedWaitingReason);
            await db.SaveChangesAsync(ct); // a new need must exist before the family/person marks read it (sensitive check)
            Result marked = await NeedWaiting.MarkAsync(
                db, need, NeedWaiting.AddedWaitingReason, input.MarkBeneficiaryWaiting, input.MarkFamilyWaiting, today, ct);
            if (marked.IsFailure)
            {
                return Result.Failure<AddNeedLineResult>(marked.Error);
            }
        }

        db.NeedLines.Add(line);
        await NeedWrites.RecomputeAsync(db, need, ct);
        return new AddNeedLineResult(need.Id, need.NeedNumber, created, line.Id);
    }

    private async Task<Result> CheckTargetAsync(NeedCategory root, Guid familyId, Guid? beneficiaryId, DateOnly today, CancellationToken ct)
    {
        if (root.Target == NeedTarget.Family && beneficiaryId is not null)
        {
            return Result.Failure(CaseDataErrors.NeedTargetFamilyOnly);
        }

        if (root.Target == NeedTarget.Beneficiary && beneficiaryId is null)
        {
            return Result.Failure(CaseDataErrors.NeedTargetBeneficiaryOnly);
        }

        if (beneficiaryId is not Guid personId)
        {
            return Result.Success();
        }

        var person = await db.Beneficiaries.Where(b => b.Id == personId && b.FamilyId == familyId && b.Status == BeneficiaryStatus.Active)
            .Select(b => new { b.DateOfBirth, b.SocialStatusId }).FirstOrDefaultAsync(ct);
        if (person is null)
        {
            return Result.Failure(CaseDataErrors.NeedBeneficiaryNotInFamily);
        }

        if (root.MinAge is short min && (IdentityRules.AgeYears(person.DateOfBirth, today) ?? -1) < min)
        {
            return Result.Failure(CaseDataErrors.NeedMinAge);
        }

        IReadOnlyList<Guid> allowed = NeedTreeIndex.StatusIds(root);
        return allowed.Count > 0 && (person.SocialStatusId is not Guid s || !allowed.Contains(s))
            ? Result.Failure(CaseDataErrors.NeedSocialStatus)
            : Result.Success();
    }
}

internal sealed class UpdateNeedLineValidator : AbstractValidator<UpdateNeedLineCommand>
{
    public UpdateNeedLineValidator()
    {
        RuleFor(c => c.Line).NotNull();
        RuleFor(c => c.Line.Description).MaximumLength(NeedLine.DescriptionMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.Quantity).GreaterThan(0).LessThanOrEqualTo(100_000).PrecisionScale(10, 2, true).When(c => c.Line?.Quantity is not null);
        RuleFor(c => c.Line.UnitCost).GreaterThanOrEqualTo(0).LessThanOrEqualTo(10_000_000).PrecisionScale(12, 2, true).When(c => c.Line?.UnitCost is not null);
        RuleFor(c => c.Line.Unit).MaximumLength(NeedLine.UnitMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.ProviderOrPlace).MaximumLength(NeedLine.ProviderMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.Notes).MaximumLength(NeedLine.NotesMax).When(c => c.Line is not null);
    }
}

/// <summary>Inventory.Beneficiaries.Update. A fulfilled or cancelled line is not edited (change its status first, 409);
/// the category stays under the need's root.</summary>
internal sealed class UpdateNeedLineHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<UpdateNeedLineCommand>
{
    public async Task<Result> HandleAsync(UpdateNeedLineCommand command, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
        Result<(NeedLine Line, Need Need)> loaded = await NeedWrites.LoadLineAsync(db, command.LineId, health, ct);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        (NeedLine line, Need need) = loaded.Value;
        NeedLineEdit e = command.Line;
        if (line.Status is NeedLineStatus.Fulfilled or NeedLineStatus.Cancelled)
        {
            // ERD rule 10: locked except the notes.
            bool same = e.CategoryId == line.CategoryId && (e.Description ?? "").Trim() == (line.Description ?? "")
                && (e.Quantity ?? line.Quantity) == line.Quantity && (e.UnitCost ?? line.UnitCost) == line.UnitCost
                && (e.Unit ?? "").Trim() == (line.Unit ?? "") && (e.Frequency is null || e.Frequency == line.Frequency.ToString())
                && e.StartDate == line.StartDate && e.NeededBy == line.NeededBy && (e.ProviderOrPlace ?? "").Trim() == (line.ProviderOrPlace ?? "")
                && (e.Priority is null || e.Priority == line.Priority.ToString());
            if (!same)
            {
                return Result.Failure(CaseDataErrors.NeedLineClosed);
            }

            line.SetNotes(e.Notes);
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        Result category = NeedWrites.CheckCategory(tree, need.CategoryId, e.CategoryId, line.CategoryId);
        if (category.IsFailure)
        {
            return category;
        }

        Result<(decimal Qty, decimal Cost, NeedFrequency Freq, NeedPriority Prio)> values =
            NeedWrites.Values(tree.ById[e.CategoryId], e.Quantity ?? line.Quantity, e.UnitCost ?? line.UnitCost, e.Frequency, e.Priority); // FC-FIX-2: an omitted value keeps the line's own (rule 9)
        if (values.IsFailure)
        {
            return values;
        }

        Result updated = line.Update(e.CategoryId, e.Description, values.Value.Qty, e.Unit, values.Value.Cost, values.Value.Freq, e.StartDate, e.NeededBy,
            e.ProviderOrPlace, values.Value.Prio, e.Notes);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        await NeedWrites.RecomputeAsync(db, need, ct);
        return Result.Success();
    }
}

internal sealed class ChangeNeedLineStatusValidator : AbstractValidator<ChangeNeedLineStatusCommand>
{
    public ChangeNeedLineStatusValidator()
    {
        RuleFor(c => c.Request).NotNull();
        RuleFor(c => c.Request.Note).MaximumLength(NeedLine.StatusNoteMax).When(c => c.Request is not null);
    }
}

/// <summary>Inventory.Beneficiaries.Update. H3: the line carries the status (with its date and note); the need's is derived.
/// Waiting and Cancelled need a reason (3..300). W3: with Waiting, the caller may also mark the need's person waiting and/or
/// the family «قائمة انتظار» - only when asked, never automatically.</summary>
internal sealed class ChangeNeedLineStatusHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, IEnumerable<INeedLineUsageProbe> usageProbes)
    : ICommandHandler<ChangeNeedLineStatusCommand>
{
    public async Task<Result> HandleAsync(ChangeNeedLineStatusCommand command, CancellationToken ct = default)
    {
        NeedLineStatusRequest r = command.Request;
        if (!EnumInput.TryParseDefined(r.Status, out NeedLineStatus status))
        {
            return Result.Failure(CaseDataErrors.NeedLineStatusInvalid);
        }

        string? note = r.Note?.Trim();
        if (status is NeedLineStatus.Waiting or NeedLineStatus.Cancelled && ReasonRules.TooShort(note))
        {
            return Result.Failure(CaseDataErrors.NeedNoteRequired);
        }

        bool health = currentUser.HasHealth();
        Result<(NeedLine Line, Need Need)> loaded = await NeedWrites.LoadLineAsync(db, command.LineId, health, ct);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        (NeedLine line, Need need) = loaded.Value;
        // RVF (gap): a line a running sponsorship or lending points at stays open until that document ends.
        if (status is NeedLineStatus.Fulfilled or NeedLineStatus.Cancelled && line.Status is not (NeedLineStatus.Fulfilled or NeedLineStatus.Cancelled))
        {
            string? live = await NeedLineUsages.DescribeAsync(usageProbes, line.Id, liveOnly: true, ct);
            if (live is not null)
            {
                return Result.Failure(CaseDataErrors.NeedLineHasLiveUsage(live));
            }
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        if (status is not (NeedLineStatus.Cancelled or NeedLineStatus.Fulfilled) && line.Status is NeedLineStatus.Cancelled or NeedLineStatus.Fulfilled
            && need.BeneficiaryId is Guid owner
            && !await db.Beneficiaries.AnyAsync(b => b.Id == owner && b.Status == BeneficiaryStatus.Active, ct))
        {
            // FC-FIX-1: a line closed because its person died or left stays closed.
            return Result.Failure(CaseDataErrors.NeedBeneficiaryNotActive);
        }

        if (status == NeedLineStatus.Waiting)
        {
            Result marked = await NeedWaiting.MarkAsync(db, need, note!, r.MarkBeneficiaryWaiting, r.MarkFamilyWaiting, today, ct);
            if (marked.IsFailure)
            {
                return marked;
            }
        }

        // FC-FIX-2 (R-H2, owner decision D-19): a closed line may be reopened. When the person already has another open need
        // under the same root (one open need per family, person and root - UX_Needs_OneOpenPerRoot), the line moves into
        // it; otherwise its own need reopens through the derived status. Under the family key, like every need write.
        Need? previous = null;
        if (line.Status is NeedLineStatus.Fulfilled or NeedLineStatus.Cancelled && NeedStatuses.IsOpen(status))
        {
            Need? open = await db.Needs.FirstOrDefaultAsync(
                n => n.Id != need.Id && n.FamilyId == need.FamilyId && n.BeneficiaryId == need.BeneficiaryId && n.CategoryId == need.CategoryId
                    && NeedStatuses.Open.Contains(n.Status), ct);
            if (open is not null)
            {
                previous = need;
                line.MoveToNeed(open.Id);
                need = open;
            }
        }

        line.ChangeStatus(status, today, note);
        if (previous is not null)
        {
            // RVF: the line's own documents move with it (NeedDocument.NeedId must equal its line's need).
            foreach (NeedDocument own in await db.NeedDocuments.Where(d => d.NeedLineId == line.Id && d.NeedId == previous.Id).ToListAsync(ct))
            {
                own.MoveToNeed(need.Id);
            }

            await db.SaveChangesAsync(ct);
            if (!await db.NeedLines.AnyAsync(l => l.NeedId == previous.Id, ct))
            {
                // Its last line moved: the empty need goes (rule 16, like a line delete) and its documents follow the line.
                foreach (NeedDocument document in await db.NeedDocuments.Where(d => d.NeedId == previous.Id).ToListAsync(ct))
                {
                    document.MoveToNeed(need.Id);
                }

                db.Needs.Remove(previous);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                await NeedWrites.RecomputeAsync(db, previous, ct);
            }
        }

        await NeedWrites.RecomputeAsync(db, need, ct);
        return Result.Success();
    }

    /// <summary>FC-FIX-1 (H2): the person/family waiting reason when the line is medical.</summary>
    public const string SensitiveWaitingReason = NeedWaiting.SensitiveReason;
}

/// <summary>FC-FIX-2: what marking a line Waiting does to its person and family - shared by the status change and an add
/// as Waiting (the prototype's «انتظار (غير متاح حاليًا)»). FC-FIX-1 (H2, owner decision): a medical line's reason never
/// leaves the line - the person / family waiting reason, read with View alone, gets a fixed text instead.</summary>
internal static class NeedWaiting
{
    public const string SensitiveReason = "انتظار بند احتياج";

    /// <summary>The reason an add as Waiting records (the prototype's own text).</summary>
    public const string AddedWaitingReason = "غير متاح حاليًا";

    public static async Task<Result> MarkAsync(
        BeneficiariesDbContext db, Need need, string note, bool markPerson, bool markFamily, DateOnly today, CancellationToken ct)
    {
        if (!markPerson && !markFamily)
        {
            return Result.Success();
        }

        string copied = await SensitiveNeeds.NeedIds(db).ContainsAsync(need.Id, ct) ? SensitiveReason : note;
        if (markPerson)
        {
            Beneficiary? person = need.BeneficiaryId is Guid pid
                ? await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == pid && b.Status == BeneficiaryStatus.Active, ct)
                : null;
            if (person is null)
            {
                return Result.Failure(CaseDataErrors.NeedBeneficiaryNotWaitable);
            }

            Result waiting = person.SetWaiting(true, today, copied);
            if (waiting.IsFailure)
            {
                return waiting.Error;
            }

        }

        if (markFamily)
        {
            Family family = await db.Families.FirstAsync(f => f.Id == need.FamilyId, ct);
            if (family.Status == FamilyStatus.Active)
            {
                family.ChangeStatus(FamilyStatus.Waiting, today, copied);
            }
        }

        return Result.Success();
    }
}

/// <summary>Inventory.Beneficiaries.Update. A data-entry fix (recorded BR-007 exception, ERD rule 16): only an OPEN line nothing refers to;
/// a need left with no line is removed with it, its documents included (FC-FIX-2).</summary>
internal sealed class DeleteNeedLineHandler(BeneficiariesDbContext db, ICurrentUser currentUser, IEnumerable<INeedLineUsageProbe> usageProbes)
    : ICommandHandler<DeleteNeedLineCommand, IReadOnlyList<string>>
{
    public async Task<Result<IReadOnlyList<string>>> HandleAsync(DeleteNeedLineCommand command, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
        Result<(NeedLine Line, Need Need)> loaded = await NeedWrites.LoadLineAsync(db, command.LineId, health, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        (NeedLine line, Need need) = loaded.Value;
        bool used = line.Status != NeedLineStatus.Open || await db.FamilyIncomes.AnyAsync(m => m.NeedLineId == line.Id, ct)
            || await db.FamilyExpenses.AnyAsync(m => m.NeedLineId == line.Id, ct)
            || await db.NeedDocuments.AnyAsync(d => d.NeedLineId == line.Id, ct);
        if (used)
        {
            return CaseDataErrors.NeedLineInUse;
        }

        // RVF (H5): no FK crosses the schemas - a sponsorship or lending naming the line (any status) blocks the delete.
        string? linked = await NeedLineUsages.DescribeAsync(usageProbes, line.Id, liveOnly: false, ct);
        if (linked is not null)
        {
            return CaseDataErrors.NeedLineLinked(linked);
        }

        List<string> paths = [];
        db.NeedLines.Remove(line);
        await db.SaveChangesAsync(ct);
        if (!await db.NeedLines.AnyAsync(l => l.NeedId == need.Id, ct))
        {
            // FC-FIX-2 (R-M5, ERD rule 16): the need goes with its last line, need-level documents included - their links and
            // attachment rows are tracked deletes (audited). RVF: their files are deleted by the endpoint after commit, like the
            // other attachment delete paths (the stored paths are returned).
            List<NeedDocument> documents = await db.NeedDocuments.Where(d => d.NeedId == need.Id).ToListAsync(ct);
            Guid[] attachmentIds = [.. documents.Select(d => d.AttachmentId)];
            db.NeedDocuments.RemoveRange(documents);
            List<Attachment> removed = await db.Attachments.Where(a => attachmentIds.Contains(a.Id)).ToListAsync(ct);
            db.Attachments.RemoveRange(removed);
            paths = [.. removed.Select(a => a.StoragePath)];
            db.Needs.Remove(need);
            await db.SaveChangesAsync(ct);
            await FamilyTotalsService.RecomputeAsync(db, need.FamilyId, ct);
            return paths;
        }

        await NeedWrites.RecomputeAsync(db, need, ct);
        return paths;
    }
}

internal sealed class UpdateNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<UpdateNeedCommand>
{
    public async Task<Result> HandleAsync(UpdateNeedCommand command, CancellationToken ct = default)
    {
        if (!EnumInput.TryParseDefined(command.Request.Priority, out NeedPriority priority))
        {
            return Result.Failure(CaseDataErrors.EnumInvalid);
        }

        if (command.Request.Notes is { Length: > Need.NotesMax })
        {
            return Result.Failure(CaseDataErrors.NeedNotesTooLong);
        }

        Result<Need> need = await NeedWrites.LoadNeedAsync(db, command.NeedId, currentUser.HasHealth(), ct);
        if (need.IsFailure)
        {
            return need;
        }

        need.Value!.Update(priority, command.Request.Notes);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ─── documents ───────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>ERD rule 15: on death or leaving, the person's open lines are cancelled («وفاة» / «ترك الأسرة») and their needs
/// recomputed (the waiting flag is cleared by the status change itself).</summary>
internal static class NeedLifecycle
{
    public static async Task CancelOpenLinesAsync(BeneficiariesDbContext db, Guid personId, BeneficiaryStatus status, DateOnly date, CancellationToken ct)
    {
        if (status == BeneficiaryStatus.Active)
        {
            return;
        }

        string note = status == BeneficiaryStatus.Deceased ? "وفاة" : "ترك الأسرة";
        List<Need> needs = await db.Needs.Where(n => n.BeneficiaryId == personId).ToListAsync(ct);
        Guid[] needIds = [.. needs.Select(n => n.Id)];
        ILookup<Guid, NeedLine> byNeed = (await db.NeedLines.Where(l => needIds.Contains(l.NeedId)).ToListAsync(ct)).ToLookup(l => l.NeedId);
        foreach (Need need in needs)
        {
            List<NeedLine> lines = [.. byNeed[need.Id]];
            List<NeedLine> open = [.. lines.Where(l => l.IsOpen)];
            if (open.Count == 0)
            {
                continue;
            }

            foreach (NeedLine line in open)
            {
                line.ChangeStatus(NeedLineStatus.Cancelled, date, note);
            }

            need.Recompute(lines);
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>RVF (H5): the other modules' documents naming a need line, as one Arabic sentence («كفالات: SPN_… · إعارات: LND_…»),
/// or null when none.</summary>
internal static class NeedLineUsages
{
    public static async Task<string?> DescribeAsync(IEnumerable<INeedLineUsageProbe> probes, Guid lineId, bool liveOnly, CancellationToken ct)
    {
        List<string> parts = [];
        foreach (INeedLineUsageProbe probe in probes)
        {
            NeedLineUsage usage = await probe.GetAsync(lineId, ct);
            IReadOnlyList<string> numbers = liveOnly ? usage.LiveNumbers : usage.Numbers;
            if (numbers.Count > 0)
            {
                parts.Add($"{usage.KindAr}: {string.Join("، ", numbers)}");
            }
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }
}
