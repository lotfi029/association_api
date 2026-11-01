using System.Text.Json;
using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using Finance.Contracts.Events;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>One relation row of a restructure body: a member and its new relation to the (new) head - never «رب الأسرة».</summary>
internal sealed class RelationInputValidator : AbstractValidator<RelationInput>
{
    public RelationInputValidator()
    {
        RuleFor(x => x.MemberId).NotEmpty();
        RuleFor(x => x.Relation).Must(s => FamilyMemberInputs.TryRelation(s, out FamilyRelation rel) && rel != FamilyRelation.Head)
            .WithMessage("صلة القرابة غير صالحة (لا تكون «رب الأسرة» هنا).");
        RuleFor(x => x.RelationOther).NotEmpty().WithMessage("اكتب صلة القرابة عند اختيار «أخرى».")
            .When(x => FamilyMemberInputs.TryRelation(x.Relation, out FamilyRelation rel) && rel == FamilyRelation.Other);
        RuleFor(x => x.RelationOther).MaximumLength(60);
    }
}

/// <summary>
/// FAM-A4 (plan §3, §4.3-4.5): what every restructure (head change, move/split, merge) shares.
/// <list type="bullet">
/// <item><b>One transaction</b> (the command decorator's), a reason (kind + 3..500 text), relations re-set relative to the
/// new head (rule 3), and a <see cref="FamilyEvent"/> on every family involved (rule 5).</item>
/// <item><b>Lock order:</b> the families' rows <c>FOR UPDATE</c> in id order → the EXCLUSIVE
/// <see cref="BeneficiaryLinkLock"/> of a family that becomes inactive (a merge's source) → the EXCLUSIVE
/// <see cref="FamilyMemberLinkLock"/> of every moved member (a sponsorship naming one holds it shared while it checks, so it
/// commits before the move - and is then retargeted by the event - or sees the member in its new family).</item>
/// <item><b>The one active head</b> (<c>UX_FamilyMembers_ActiveHead</c>): a family's old head steps down in a first save, and
/// only then does the new one take over, in a second - one save would let the database see two heads at once.</item>
/// </list>
/// </summary>
internal static class RestructureRules
{
    public static void Reason<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, string>> kind, System.Linq.Expressions.Expression<Func<T, string>> text)
    {
        v.RuleFor(kind).Must(k => EnumInput.TryParseDefined(k, out FamilyReasonKind _)).WithMessage("نوع السبب غير صالح.");
        v.RuleFor(text).NotEmpty().WithMessage("اكتب سبب التغيير.")
            .Length(FamilyEvent.ReasonTextMin, FamilyEvent.ReasonTextMax).WithMessage("السبب من 3 إلى 500 حرف.");
    }

    /// <summary>The families' rows <c>FOR UPDATE</c>, in id order (the first lock of every restructure).</summary>
    public static async Task LockFamiliesAsync(BeneficiariesDbContext db, IEnumerable<Guid> familyIds, CancellationToken ct)
    {
        Guid[] ids = [.. familyIds.Distinct().Order()];
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM ben.\"Beneficiaries\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(ct);
    }

    /// <summary>The relations must name exactly <paramref name="expected"/> (each once).</summary>
    public static Dictionary<Guid, (FamilyRelation Relation, string? Other)>? Match(IReadOnlyList<RelationInput>? given, IReadOnlyCollection<Guid> expected)
    {
        IReadOnlyList<RelationInput> list = given ?? [];
        if (list.Select(r => r.MemberId).Distinct().Count() != list.Count || list.Count != expected.Count || !list.All(r => expected.Contains(r.MemberId)))
        {
            return null;
        }

        return list.ToDictionary(r => r.MemberId, r =>
        {
            FamilyMemberInputs.TryRelation(r.Relation, out FamilyRelation rel);
            return (rel, rel == FamilyRelation.Other ? r.RelationOther : null);
        });
    }

    public static async Task<IReadOnlyList<FamilyRestructureBlocker>> BlockersAsync(
        IEnumerable<IFamilyRestructureBlockerProbe> probes, Guid familyId, CancellationToken ct)
    {
        List<FamilyRestructureBlocker> all = [];
        foreach (IFamilyRestructureBlockerProbe probe in probes)
        {
            all.AddRange((await probe.CountAsync(familyId, ct)).Where(b => b.Count > 0));
        }

        return all;
    }

    public static Guid? Actor(ICurrentUser user) => Guid.TryParse(user.UserId, out Guid id) ? id : null;

    public static string Json(object payload) => JsonSerializer.Serialize(payload);

    public static object Ref(FamilyMember m) => new { id = m.Id, number = m.MemberNumber, fullNameAr = m.FullNameAr };
}

/// <summary>What the old head becomes (plan §4.3).</summary>
internal enum OldHeadOutcome
{
    StaysMember = 1,
    Deceased = 2,
    Left = 3,
}

internal sealed class ChangeFamilyHeadValidator : AbstractValidator<ChangeFamilyHeadCommand>
{
    public ChangeFamilyHeadValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.NewHeadMemberId).NotEmpty();
        RuleFor(c => c.OldHeadStatus).Must(s => EnumInput.TryParseDefined(s, out OldHeadOutcome _))
            .WithMessage("مصير رب الأسرة السابق: StaysMember أو Deceased أو Left.");
        RestructureRules.Reason(this, c => c.ReasonKind, c => c.ReasonText);
        RuleForEach(c => c.Relations).SetValidator(new RelationInputValidator());
    }
}

/// <summary>Inventory.Beneficiaries.Restructure (plan §4.3) - one call, one transaction, one <c>HeadChanged</c> event.
/// FAM-A5 (F1): an old head recorded Deceased or Left is checked like a member status change (409
/// <c>FamilyMember.HasLiveSponsorship</c>).</summary>
internal sealed class ChangeFamilyHeadHandler(
    BeneficiariesDbContext db, IEnumerable<IFamilyMemberUsageProbe> probes, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ChangeFamilyHeadCommand>
{
    public async Task<Result> HandleAsync(ChangeFamilyHeadCommand command, CancellationToken ct = default)
    {
        await RestructureRules.LockFamiliesAsync(db, [command.FamilyId], ct);
        Beneficiary? family = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == command.FamilyId, ct);
        if (family is null)
        {
            return Result.Failure(BeneficiaryErrors.NotFound);
        }

        if (family.MergedIntoId is not null)
        {
            return Result.Failure(FamilyErrors.AlreadyMerged);
        }

        List<FamilyMember> active = await db.FamilyMembers.Where(m => m.FamilyId == family.Id && m.Status == MemberStatus.Active).ToListAsync(ct);
        FamilyMember? newHead = active.FirstOrDefault(m => m.Id == command.NewHeadMemberId);
        if (newHead is null || newHead.IsHead)
        {
            return Result.Failure(FamilyErrors.NewHeadInvalid);
        }

        FamilyMember? oldHead = active.FirstOrDefault(m => m.IsHead);
        Dictionary<Guid, (FamilyRelation Relation, string? Other)>? relations =
            RestructureRules.Match(command.Relations, [.. active.Where(m => m.Id != newHead.Id).Select(m => m.Id)]);
        if (relations is null)
        {
            return Result.Failure(FamilyErrors.RelationsIncomplete);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        EnumInput.TryParseDefined(command.OldHeadStatus, out OldHeadOutcome outcome);

        // FAM-A5 (F1): an old head who dies or leaves must not stay named by a live sponsorship.
        if (oldHead is not null && outcome is OldHeadOutcome.Deceased or OldHeadOutcome.Left)
        {
            Result live = await FamilyMemberWriter.CheckNoLiveUsageAsync(db, probes, oldHead.Id, ct);
            if (live.IsFailure)
            {
                return live;
            }
        }

        var before = active.Select(m => new { m.Id, m.MemberNumber, relation = m.Relation.ToString() }).ToList();
        string familyNameBefore = family.FullNameAr;

        // 1st save: the old head steps down (and may leave or die) - the database never holds two active heads.
        if (oldHead is not null)
        {
            (FamilyRelation relation, string? other) = relations[oldHead.Id];
            MemberStatus status = outcome switch
            {
                OldHeadOutcome.Deceased => MemberStatus.Deceased,
                OldHeadOutcome.Left => MemberStatus.Left,
                _ => MemberStatus.Active,
            };
            oldHead.StepDown(relation, other, status, command.StatusDate ?? today, status == MemberStatus.Active ? null : command.ReasonText);
            await db.SaveChangesAsync(ct);
        }

        // 2nd save: the new head, everyone's relation to them, the family name, the event.
        newHead.MakeHead();
        foreach (FamilyMember m in active.Where(m => m.Id != newHead.Id && m.Id != oldHead?.Id))
        {
            (FamilyRelation relation, string? other) = relations[m.Id];
            m.SetRelation(relation, other);
        }

        if (command.UpdateFamilyName)
        {
            family.Rename(newHead.FullNameAr);
        }

        EnumInput.TryParseDefined(command.ReasonKind, out FamilyReasonKind reasonKind);
        db.FamilyEvents.Add(FamilyEvent.Record(
            family.Id, FamilyEventKind.HeadChanged, reasonKind, command.ReasonText,
            RestructureRules.Json(new
            {
                fromHead = oldHead is null ? null : RestructureRules.Ref(oldHead),
                toHead = RestructureRules.Ref(newHead),
                oldHeadStatus = outcome.ToString(),
                relationsBefore = before,
                relationsAfter = active.Select(m => new { m.Id, m.MemberNumber, relation = m.Relation.ToString() }).ToList(),
                familyNameBefore,
                familyNameAfter = family.FullNameAr,
            }),
            RestructureRules.Actor(currentUser), timeProvider.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class MoveFamilyMembersValidator : AbstractValidator<MoveFamilyMembersCommand>
{
    public MoveFamilyMembersValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.MemberIds).NotEmpty().WithMessage("اختر فردًا واحدًا على الأقل.")
            .Must(ids => ids is null || ids.Distinct().Count() == ids.Count).WithMessage("الأفراد مكررون.");
        RuleFor(c => c.Target).NotNull()
            .Must(t => t is null || ExactlyOneTarget(t))
            .WithMessage("اختر أسرة قائمة أو أسرة جديدة، لا الاثنين.");
        When(c => c.Target?.NewFamily is not null, () =>
        {
            RuleFor(c => c.Target.NewFamily!.FullNameAr).NotEmpty().MaximumLength(150);
            RuleFor(c => c.Target.NewFamily!.SocialStatusId).NotEmpty();
            RuleFor(c => c.Target.NewFamily!.Phone).MaximumLength(30);
            RuleFor(c => c.Target.NewFamily!.Address).MaximumLength(300);
            RuleFor(c => c.Target.NewFamily!.Notes).MaximumLength(500);
            RuleFor(c => c.Target.NewFamily!.IncomeSources).MaximumLength(Beneficiary.IncomeSourcesMax);
            RuleFor(c => c.Target.NewFamily!.MonthlyIncome).GreaterThanOrEqualTo(0).PrecisionScale(12, 2, true);
            RuleFor(c => c.Target.NewFamily!.CaseTypeIds).NotNull().Must(ids => ids is { Count: >= 1 and <= BeneficiaryClassification.MaxCaseTypes } && ids.Distinct().Count() == ids.Count)
                .WithMessage($"عدد أنواع الحالة من 1 إلى {BeneficiaryClassification.MaxCaseTypes}، دون تكرار.");
        });
        RestructureRules.Reason(this, c => c.ReasonKind, c => c.ReasonText);
        RuleForEach(c => c.Relations).SetValidator(new RelationInputValidator());
        RuleForEach(c => c.SourceRelations).SetValidator(new RelationInputValidator());
    }

    private static bool ExactlyOneTarget(MoveTargetInput target)
    {
        bool existing = target.ExistingFamilyId is not null;
        bool created = target.NewFamily is not null;
        return existing != created;
    }
}

/// <summary>
/// Inventory.Beneficiaries.Restructure (plan §4.4): move members to an existing family, or split them into a new one
/// (a new <c>BEN_</c> number). The moved members keep their <c>BEN_FAM_</c> numbers. The source family is never left
/// without an active head. Sponsorships naming a moved member follow it through <see cref="FamilyMembersMoved"/>.
/// </summary>
internal sealed class MoveFamilyMembersHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, IEnumerable<IFamilyRestructureBlockerProbe> probes)
    : ICommandHandler<MoveFamilyMembersCommand, MoveResult>
{
    public async Task<Result<MoveResult>> HandleAsync(MoveFamilyMembersCommand command, CancellationToken ct = default)
    {
        Guid? existingId = command.Target.ExistingFamilyId;
        await RestructureRules.LockFamiliesAsync(db, existingId is Guid t ? [command.FamilyId, t] : [command.FamilyId], ct);
        Beneficiary? source = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == command.FamilyId, ct);
        if (source is null)
        {
            return Result.Failure<MoveResult>(BeneficiaryErrors.NotFound);
        }

        if (source.MergedIntoId is not null)
        {
            return Result.Failure<MoveResult>(FamilyErrors.AlreadyMerged);
        }

        List<FamilyMember> active = await db.FamilyMembers.Where(m => m.FamilyId == source.Id && m.Status == MemberStatus.Active).ToListAsync(ct);
        List<FamilyMember> moved = [.. active.Where(m => command.MemberIds.Contains(m.Id))];
        if (moved.Count != command.MemberIds.Count)
        {
            return Result.Failure<MoveResult>(FamilyErrors.MembersInvalid);
        }

        // The target: an existing active family (with an active head), or the new family's head among the moved members.
        Beneficiary? target = null;
        FamilyMember? targetHead = null;
        Guid? splitHeadId = command.Target.NewFamily?.HeadMemberId;
        if (existingId is Guid targetId)
        {
            if (targetId == source.Id)
            {
                return Result.Failure<MoveResult>(FamilyErrors.SameFamily);
            }

            target = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == targetId, ct);
            if (target is null)
            {
                return Result.Failure<MoveResult>(BeneficiaryErrors.NotFound);
            }

            if (target.MergedIntoId is not null)
            {
                return Result.Failure<MoveResult>(FamilyErrors.AlreadyMerged);
            }

            if (!target.IsActive)
            {
                return Result.Failure<MoveResult>(FamilyErrors.TargetInactive);
            }

            targetHead = await db.FamilyMembers.FirstOrDefaultAsync(m => m.FamilyId == targetId && m.IsHead && m.Status == MemberStatus.Active, ct);
            if (targetHead is null)
            {
                return Result.Failure<MoveResult>(FamilyErrors.NoActiveHead);
            }
        }
        else if (splitHeadId is not Guid headId || moved.All(m => m.Id != headId))
        {
            return Result.Failure<MoveResult>(FamilyErrors.NewHeadInvalid);
        }

        Dictionary<Guid, (FamilyRelation Relation, string? Other)>? relations =
            RestructureRules.Match(command.Relations, [.. moved.Where(m => m.Id != splitHeadId).Select(m => m.Id)]);
        if (relations is null)
        {
            return Result.Failure<MoveResult>(FamilyErrors.RelationsIncomplete);
        }

        // The source's head moving: a new head from those who stay, their relations to them, and no open loan (plan §4.4).
        FamilyMember? sourceHead = active.FirstOrDefault(m => m.IsHead);
        bool headMoves = sourceHead is not null && moved.Contains(sourceHead);
        FamilyMember? sourceNewHead = null;
        Dictionary<Guid, (FamilyRelation Relation, string? Other)>? sourceRelations = null;
        if (headMoves)
        {
            sourceNewHead = active.FirstOrDefault(m => m.Id == command.SourceNewHeadId && !moved.Contains(m));
            if (sourceNewHead is null)
            {
                return Result.Failure<MoveResult>(FamilyErrors.HeadMoveNeedsReplacement);
            }

            sourceRelations = RestructureRules.Match(
                command.SourceRelations, [.. active.Where(m => !moved.Contains(m) && m.Id != sourceNewHead.Id).Select(m => m.Id)]);
            if (sourceRelations is null)
            {
                return Result.Failure<MoveResult>(FamilyErrors.RelationsIncomplete);
            }

            if ((await RestructureRules.BlockersAsync(probes, source.Id, ct)).Any(b => b.Code == "openLoan"))
            {
                return Result.Failure<MoveResult>(FamilyErrors.MemberHasOpenLoan);
            }
        }
        else if (command.SourceNewHeadId is not null)
        {
            return Result.Failure<MoveResult>(FamilyErrors.NewHeadInvalid);
        }

        // A split's new family: the family-create checks, then its row.
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        if (command.Target.NewFamily is NewFamilyInput nf)
        {
            if (!await db.SocialStatuses.AnyAsync(s => s.Id == nf.SocialStatusId, ct))
            {
                return Result.Failure<MoveResult>(BeneficiaryErrors.SocialStatusNotFound);
            }

            Result check = await BeneficiaryClassification.CheckAsync(db, nf.CaseTypeIds, nf.PriorityId, null, null, ct);
            if (check.IsSuccess)
            {
                check = await FamilyIncome.CheckAsync(db, nf.IncomeStatusId, null, ct);
            }

            if (check.IsFailure)
            {
                return Result.Failure<MoveResult>(check.Error);
            }

            string number = await DocumentNumbering.NextAsync(db, "ben_number_seq", "BEN", 4, ct);
            target = Beneficiary.Create(
                number, nf.FullNameAr, nf.Phone, nf.SocialStatusId, nf.PriorityId, nf.DeclaredHouseholdSize, nf.Address, nf.Notes, today,
                nf.IncomeStatusId, nf.MonthlyIncome, nf.IncomeSources);
            db.Beneficiaries.Add(target);
            await BeneficiaryClassification.SetCaseTypesAsync(db, target.Id, nf.CaseTypeIds, ct);
            await db.SaveChangesAsync(ct);
        }

        await AdvisoryLock.AcquireXactAsync(db, [.. moved.Select(m => FamilyMemberLinkLock.KeyFor(m.Id))], ct);
        var before = moved.Select(m => new { m.Id, m.MemberNumber, relation = m.Relation.ToString() }).ToList();

        // 1st save: every moved member leaves (a moving head steps down) - no family holds two active heads at any point.
        foreach (FamilyMember m in moved)
        {
            (FamilyRelation relation, string? other) = m.Id == splitHeadId ? (FamilyRelation.Other, "رب الأسرة الجديدة") : relations[m.Id];
            m.MoveTo(target!.Id, relation, other);
        }

        await db.SaveChangesAsync(ct);

        // 2nd save: the new heads, the relations to them, the events and the outbox row.
        moved.FirstOrDefault(m => m.Id == splitHeadId)?.MakeHead();
        if (sourceNewHead is not null)
        {
            sourceNewHead.MakeHead();
            foreach (FamilyMember m in active.Where(m => !moved.Contains(m) && m.Id != sourceNewHead.Id))
            {
                (FamilyRelation relation, string? other) = sourceRelations![m.Id];
                m.SetRelation(relation, other);
            }
        }

        EnumInput.TryParseDefined(command.ReasonKind, out FamilyReasonKind reasonKind);
        Guid? actor = RestructureRules.Actor(currentUser);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        bool split = command.Target.NewFamily is not null;
        object payload(Beneficiary other) => new
        {
            members = moved.Select(m => new { m.Id, m.MemberNumber, m.FullNameAr, relationAfter = m.Relation.ToString() }).ToList(),
            relationsBefore = before,
            otherFamily = new { id = other.Id, number = other.BeneficiaryNumber, fullNameAr = other.FullNameAr },
            sourceHeadChanged = headMoves,
            sourceNewHead = sourceNewHead is null ? null : RestructureRules.Ref(sourceNewHead),
        };
        var sourceEvent = FamilyEvent.Record(
            source.Id, split ? FamilyEventKind.Split : FamilyEventKind.MembersMovedOut, reasonKind, command.ReasonText,
            RestructureRules.Json(payload(target!)), actor, now);
        db.FamilyEvents.Add(sourceEvent);
        db.FamilyEvents.Add(FamilyEvent.Record(
            target!.Id, FamilyEventKind.MembersMovedIn, reasonKind, command.ReasonText, RestructureRules.Json(payload(source)), actor, now));
        if (headMoves)
        {
            db.FamilyEvents.Add(FamilyEvent.Record(
                source.Id, FamilyEventKind.HeadChanged, reasonKind, command.ReasonText,
                RestructureRules.Json(new
                {
                    fromHead = RestructureRules.Ref(sourceHead!),
                    toHead = RestructureRules.Ref(sourceNewHead!),
                    oldHeadStatus = "MovedOut",
                    relationsAfter = active.Where(m => !moved.Contains(m)).Select(m => new { m.Id, m.MemberNumber, relation = m.Relation.ToString() }).ToList(),
                }),
                actor, now));
        }

        db.Outbox().Enqueue(new FamilyMembersMoved(
            Guid.CreateVersion7(), timeProvider.GetUtcNow(), sourceEvent.Id, [.. moved.Select(m => m.Id)], source.Id, target.Id));
        await db.SaveChangesAsync(ct);
        return Result.Success(new MoveResult(target.Id, target.BeneficiaryNumber));
    }
}

internal sealed class MergeFamilyValidator : AbstractValidator<MergeFamilyCommand>
{
    public MergeFamilyValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.IntoFamilyId).NotEmpty();
        RestructureRules.Reason(this, c => c.ReasonKind, c => c.ReasonText);
        RuleForEach(c => c.Relations).SetValidator(new RelationInputValidator());
    }
}

/// <summary>
/// Inventory.Beneficiaries.Restructure (plan §4.5): every active member of the source moves into the target (the source's
/// head becomes an ordinary member). The source is never deleted: inactive, <c>MergedIntoId</c> set, its history (its
/// distributions, meals, payments, its deceased or departed members) stays on it. Refused while anything would be
/// stranded on an inactive family (<see cref="IFamilyRestructureBlockerProbe"/>). Sponsorships follow through
/// <see cref="FamilyMerged"/>.
/// </summary>
internal sealed class MergeFamilyHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, IEnumerable<IFamilyRestructureBlockerProbe> probes)
    : ICommandHandler<MergeFamilyCommand>
{
    public async Task<Result> HandleAsync(MergeFamilyCommand command, CancellationToken ct = default)
    {
        if (command.IntoFamilyId == command.FamilyId)
        {
            return Result.Failure(FamilyErrors.SameFamily);
        }

        await RestructureRules.LockFamiliesAsync(db, [command.FamilyId, command.IntoFamilyId], ct);
        // The source becomes inactive: no new link may land on it meanwhile (BS-A4's key, held exclusively).
        await AdvisoryLock.AcquireXactAsync(db, [BeneficiaryLinkLock.KeyFor(command.FamilyId)], ct);
        Beneficiary? source = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == command.FamilyId, ct);
        Beneficiary? target = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == command.IntoFamilyId, ct);
        if (source is null || target is null)
        {
            return Result.Failure(BeneficiaryErrors.NotFound);
        }

        if (source.MergedIntoId is not null || target.MergedIntoId is not null)
        {
            return Result.Failure(FamilyErrors.AlreadyMerged);
        }

        if (!target.IsActive)
        {
            return Result.Failure(FamilyErrors.TargetInactive);
        }

        if (!await db.FamilyMembers.AnyAsync(m => m.FamilyId == target.Id && m.IsHead && m.Status == MemberStatus.Active, ct))
        {
            return Result.Failure(FamilyErrors.NoActiveHead);
        }

        IReadOnlyList<FamilyRestructureBlocker> blockers = await RestructureRules.BlockersAsync(probes, source.Id, ct);
        if (blockers.Count > 0)
        {
            object[] rows = [.. blockers.Select(b => (object)new { code = b.Code, moduleAr = b.ModuleAr, kindAr = b.KindAr, count = b.Count })];
            return blockers.Any(b => b.Code == "openLoan")
                ? Result.Failure(FamilyErrors.MergeOpenLoan with { Extensions = new Dictionary<string, object?> { ["blockers"] = rows } })
                : Result.Failure(FamilyErrors.MergePendingDocuments(string.Join("، ", blockers.Select(b => $"{b.KindAr}: {b.Count}")), rows));
        }

        List<FamilyMember> moved = await db.FamilyMembers.Where(m => m.FamilyId == source.Id && m.Status == MemberStatus.Active).ToListAsync(ct);
        Dictionary<Guid, (FamilyRelation Relation, string? Other)>? relations = RestructureRules.Match(command.Relations, [.. moved.Select(m => m.Id)]);
        if (relations is null)
        {
            return Result.Failure(FamilyErrors.RelationsIncomplete);
        }

        await AdvisoryLock.AcquireXactAsync(db, [.. moved.Select(m => FamilyMemberLinkLock.KeyFor(m.Id))], ct);
        var before = moved.Select(m => new { m.Id, m.MemberNumber, m.FullNameAr, relation = m.Relation.ToString(), m.IsHead }).ToList();
        foreach (FamilyMember m in moved)
        {
            (FamilyRelation relation, string? other) = relations[m.Id];
            m.MoveTo(target.Id, relation, other);
        }

        source.MarkMergedInto(target.Id);
        EnumInput.TryParseDefined(command.ReasonKind, out FamilyReasonKind reasonKind);
        Guid? actor = RestructureRules.Actor(currentUser);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        var members = moved.Select(m => new { m.Id, m.MemberNumber, m.FullNameAr, relationAfter = m.Relation.ToString() }).ToList();
        var sourceEvent = FamilyEvent.Record(
            source.Id, FamilyEventKind.MergedInto, reasonKind, command.ReasonText,
            RestructureRules.Json(new { otherFamily = new { id = target.Id, number = target.BeneficiaryNumber, fullNameAr = target.FullNameAr }, members, relationsBefore = before }),
            actor, now);
        db.FamilyEvents.Add(sourceEvent);
        db.FamilyEvents.Add(FamilyEvent.Record(
            target.Id, FamilyEventKind.MergedFrom, reasonKind, command.ReasonText,
            RestructureRules.Json(new { otherFamily = new { id = source.Id, number = source.BeneficiaryNumber, fullNameAr = source.FullNameAr }, members, relationsBefore = before }),
            actor, now));
        db.Outbox().Enqueue(new FamilyMerged(Guid.CreateVersion7(), timeProvider.GetUtcNow(), sourceEvent.Id, source.Id, target.Id));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetFamilyRestructureBlockersHandler(BeneficiariesDbContext db, IEnumerable<IFamilyRestructureBlockerProbe> probes)
    : IQueryHandler<GetFamilyRestructureBlockersQuery, IReadOnlyList<FamilyRestructureBlocker>>
{
    public async Task<Result<IReadOnlyList<FamilyRestructureBlocker>>> HandleAsync(GetFamilyRestructureBlockersQuery query, CancellationToken ct = default) =>
        !await db.Beneficiaries.AnyAsync(b => b.Id == query.FamilyId, ct)
            ? Result.Failure<IReadOnlyList<FamilyRestructureBlocker>>(BeneficiaryErrors.NotFound)
            : Result.Success(await RestructureRules.BlockersAsync(probes, query.FamilyId, ct));
}

/// <summary>Inventory.Beneficiaries.View (plan §2.4) «سجل الأسرة» - newest first, with the actor's name (one directory call).</summary>
internal sealed class GetFamilyEventsHandler(BeneficiariesDbContext db, IEmployeeDirectory employees)
    : IQueryHandler<GetFamilyEventsQuery, IReadOnlyList<FamilyEventDto>>
{
    public async Task<Result<IReadOnlyList<FamilyEventDto>>> HandleAsync(GetFamilyEventsQuery query, CancellationToken ct = default)
    {
        if (!await db.Beneficiaries.AnyAsync(b => b.Id == query.FamilyId, ct))
        {
            return Result.Failure<IReadOnlyList<FamilyEventDto>>(BeneficiaryErrors.NotFound);
        }

        List<FamilyEvent> events = await db.FamilyEvents.AsNoTracking()
            .Where(e => e.FamilyId == query.FamilyId).OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id).ToListAsync(ct);
        Guid[] actorIds = [.. events.Select(e => e.ActorId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> names = actorIds.Length == 0 ? [] : (await employees.GetAsync(actorIds, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
        return Result.Success<IReadOnlyList<FamilyEventDto>>([.. events.Select(e => new FamilyEventDto(
            e.Id, e.Kind.ToString(), FamilyLabels.KindAr(e.Kind), e.ReasonKind.ToString(), FamilyLabels.ReasonAr(e.ReasonKind), e.ReasonText,
            JsonDocument.Parse(e.Payload).RootElement.Clone(), e.ActorId,
            e.ActorId is Guid a ? names.GetValueOrDefault(a) : null, e.AtUtc))]);
    }
}
