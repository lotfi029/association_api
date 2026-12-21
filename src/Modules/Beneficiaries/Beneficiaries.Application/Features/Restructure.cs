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
        RuleFor(x => x.BeneficiaryId).NotEmpty();
        RuleFor(x => x.Relation).Must(s => BeneficiaryInputs.TryRelation(s, out FamilyRelation rel) && rel != FamilyRelation.Head)
            .WithMessage("صلة القرابة غير صالحة (لا تكون «العائل» هنا).");
        RuleFor(x => x.RelationOther).NotEmpty().WithMessage("اكتب صلة القرابة عند اختيار «أخرى».")
            .When(x => BeneficiaryInputs.TryRelation(x.Relation, out FamilyRelation rel) && rel == FamilyRelation.Other);
        RuleFor(x => x.RelationOther).MaximumLength(60);
    }
}

/// <summary>
/// FAM-A4 (plan §3, §4.3-4.5): what every restructure (head change, move/split, merge) shares.
/// <list type="bullet">
/// <item><b>One transaction</b> (the command decorator's), a reason (kind + 3..500 text), relations re-set relative to the
/// new head (rule 3), and a <see cref="FamilyEvent"/> on every family involved (rule 5).</item>
/// <item><b>Lock order (FC-FIX-1/H1):</b> the EXCLUSIVE <see cref="FamilyLinkLock"/> of every family involved (ascending)
/// → the families' rows <c>FOR UPDATE</c> in id order → the EXCLUSIVE
/// <see cref="BeneficiaryLinkLock"/> of every moved member (a sponsorship naming one holds it shared while it checks, so it
/// commits before the move - and is then retargeted by the event - or sees the member in its new family).</item>
/// <item><b>The one active head</b> (<c>UX_Beneficiaries_ActiveHead</c>): a family's old head steps down in a first save, and
/// only then does the new one take over, in a second - one save would let the database see two heads at once.</item>
/// </list>
/// </summary>
internal static class RestructureRules
{
    /// <summary>NWF N2 (D24, 06 "Moves and merges"): who among <paramref name="candidates"/> (Draft needs that would move) has a
    /// Draft document waiting in another module - the person's name, or «الأسرة» for a family-level need. Taken under the need
    /// keys (after the family keys the caller holds), so a «تنفيذ» press can't add a document between this check and the move.</summary>
    public static async Task<List<string>> NeedDocumentHoldersAsync(
        BeneficiariesDbContext db, IEnumerable<Beneficiaries.Contracts.Needs.INeedUsageProbe> needProbes,
        IQueryable<Domain.Needs.Need> candidates, bool health, CancellationToken ct)
    {
        var drafts = await candidates.Where(n => n.Status == Domain.Needs.NeedStatus.Draft)
            .Select(n => new { n.Id, n.BeneficiaryId }).ToListAsync(ct);
        if (drafts.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. drafts.Select(d => d.Id)];
        await AdvisoryLock.AcquireXactAsync(db, Beneficiaries.Contracts.Needs.NeedLocks.Keys(ids), ct);
        HashSet<Guid> waiting = [];
        foreach (Beneficiaries.Contracts.Needs.INeedUsageProbe probe in needProbes)
        {
            waiting.UnionWith((await probe.GetAsync(ids, ct)).Where(u => u.DraftNumbers.Count > 0).Select(u => u.NeedId));
        }

        if (waiting.Count == 0)
        {
            return [];
        }

        // Owner, N2 review: without Members.Health a hidden need names nobody. Only the visible holders are named; when every
        // waiting need is hidden the refusal is the generic «الأسرة» text, so the caller learns no name and no need.
        if (!health)
        {
            List<Guid> waitingIds = [.. waiting];
            waiting.ExceptWith(await SensitiveNeeds.NeedIds(db).Where(id => waitingIds.Contains(id)).ToListAsync(ct));
            if (waiting.Count == 0)
            {
                return ["الأسرة"];
            }
        }

        Guid?[] people = [.. drafts.Where(d => waiting.Contains(d.Id)).Select(d => d.BeneficiaryId).Distinct()];

        Guid[] personIds = [.. people.OfType<Guid>()];
        Dictionary<Guid, string> names = await db.Beneficiaries.Where(b => personIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.FullNameAr, ct);
        return [.. people.Select(p => p is Guid id ? names.GetValueOrDefault(id, "—") : "الأسرة").Order(StringComparer.Ordinal)];
    }

    public static void Reason<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, string>> kind, System.Linq.Expressions.Expression<Func<T, string>> text)
    {
        v.RuleFor(kind).Must(k => EnumInput.TryParseDefined(k, out FamilyReasonKind _)).WithMessage("نوع السبب غير صالح.");
        v.RuleFor(text).NotEmpty().WithMessage("اكتب سبب التغيير.")
            .Length(FamilyEvent.ReasonTextMin, FamilyEvent.ReasonTextMax).WithMessage("السبب من 3 إلى 500 حرف.");
    }

    /// <summary>FC-FIX-1 (H1): the families' EXCLUSIVE <see cref="FamilyLinkLock"/> keys first (ascending), then their rows
    /// <c>FOR UPDATE</c> in id order - the first locks of every restructure. Every need, money and member writer takes the
    /// key and then updates the family row (the stored totals), so taking the row before the key here deadlocked (40P01).
    /// The later key calls in each handler are re-entrant no-ops.</summary>
    public static async Task LockFamiliesAsync(BeneficiariesDbContext db, IEnumerable<Guid> familyIds, CancellationToken ct)
    {
        Guid[] ids = [.. familyIds.Distinct().Order()];
        await AdvisoryLock.AcquireXactAsync(db, [.. ids.Select(FamilyLinkLock.KeyFor)], ct);
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM ben.\"Families\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(ct);
    }

    /// <summary>The relations must name exactly <paramref name="expected"/> (each once).</summary>
    public static Dictionary<Guid, (FamilyRelation Relation, string? Other)>? Match(IReadOnlyList<RelationInput>? given, IReadOnlyCollection<Guid> expected)
    {
        IReadOnlyList<RelationInput> list = given ?? [];
        if (list.Select(r => r.BeneficiaryId).Distinct().Count() != list.Count || list.Count != expected.Count || !list.All(r => expected.Contains(r.BeneficiaryId)))
        {
            return null;
        }

        return list.ToDictionary(r => r.BeneficiaryId, r =>
        {
            BeneficiaryInputs.TryRelation(r.Relation, out FamilyRelation rel);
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

    public static object Ref(Beneficiary m) => new { id = m.Id, number = m.BeneficiaryNumber, fullNameAr = m.FullNameAr };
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
            .WithMessage("مصير العائل السابق: StaysMember أو Deceased أو Left.");
        RestructureRules.Reason(this, c => c.ReasonKind, c => c.ReasonText);
        RuleForEach(c => c.Relations).SetValidator(new RelationInputValidator());
    }
}

/// <summary>Inventory.Families.Restructure (plan §4.3) - one call, one transaction, one <c>HeadChanged</c> event.
/// FAM-A5 (F1): an old head recorded Deceased or Left is checked like a member status change (409
/// <c>Beneficiary.HasLiveSponsorship</c>).</summary>
internal sealed class ChangeFamilyHeadHandler(
    BeneficiariesDbContext db, IEnumerable<IBeneficiaryUsageProbe> probes, IEnumerable<IFamilyRestructureBlockerProbe> blockers,
    ICurrentUser currentUser, TimeProvider timeProvider, IEnumerable<Beneficiaries.Contracts.Needs.INeedUsageProbe> needProbes)
    : ICommandHandler<ChangeFamilyHeadCommand, IReadOnlyList<string>>
{
    public async Task<Result<IReadOnlyList<string>>> HandleAsync(ChangeFamilyHeadCommand command, CancellationToken ct = default)
    {
        await RestructureRules.LockFamiliesAsync(db, [command.FamilyId], ct);
        Family? family = await db.Families.FirstOrDefaultAsync(b => b.Id == command.FamilyId, ct);
        if (family is null)
        {
            return Result.Failure<IReadOnlyList<string>>(FamilyErrors.NotFound);
        }

        if (family.MergedIntoId is not null)
        {
            return Result.Failure<IReadOnlyList<string>>(FamilyErrors.AlreadyMerged);
        }

        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(family.Id)], ct); // FC A2 (F8): family key before person keys
        List<Beneficiary> active = await db.Beneficiaries.Where(m => m.FamilyId == family.Id && m.Status == BeneficiaryStatus.Active).ToListAsync(ct);
        Beneficiary? newHead = active.FirstOrDefault(m => m.Id == command.NewHeadMemberId);
        if (newHead is null || newHead.IsHead)
        {
            return Result.Failure<IReadOnlyList<string>>(FamilyErrors.NewHeadInvalid);
        }

        Beneficiary? oldHead = active.FirstOrDefault(m => m.IsHead);
        Dictionary<Guid, (FamilyRelation Relation, string? Other)>? relations =
            RestructureRules.Match(command.Relations, [.. active.Where(m => m.Id != newHead.Id).Select(m => m.Id)]);
        if (relations is null)
        {
            return Result.Failure<IReadOnlyList<string>>(FamilyErrors.RelationsIncomplete);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        EnumInput.TryParseDefined(command.OldHeadStatus, out OldHeadOutcome outcome);

        // FAM-A5 (F1): an old head who dies or leaves must not stay named by a live sponsorship.
        if (oldHead is not null && outcome is OldHeadOutcome.Deceased or OldHeadOutcome.Left)
        {
            Result live = await BeneficiaryWriter.CheckNoLiveUsageAsync(db, probes, oldHead.Id, ct);
            if (live.IsFailure)
            {
                return Result.Failure<IReadOnlyList<string>>(live.Error);
            }
        }

        var before = active.Select(m => new { m.Id, m.BeneficiaryNumber, relation = m.Relation.ToString() }).ToList();
        string familyNameBefore = family.NameAr;

        IReadOnlyList<string> warnings = [];

        // 1st save: the old head steps down (and may leave or die) - the database never holds two active heads.
        if (oldHead is not null)
        {
            (FamilyRelation relation, string? other) = relations[oldHead.Id];
            BeneficiaryStatus status = outcome switch
            {
                OldHeadOutcome.Deceased => BeneficiaryStatus.Deceased,
                OldHeadOutcome.Left => BeneficiaryStatus.Left,
                _ => BeneficiaryStatus.Active,
            };
            Result steppedDown = oldHead.StepDown(relation, other, status, command.StatusDate ?? today, status == BeneficiaryStatus.Active ? null : command.ReasonText);
            if (steppedDown.IsFailure)
            {
                return Result.Failure<IReadOnlyList<string>>(steppedDown.Error);
            }

            await db.SaveChangesAsync(ct);
            await Needs.NeedLifecycle.CancelDraftNeedsAsync(db, needProbes, oldHead.Id, status, command.StatusDate ?? today, ct); // ERD rule 15
            if (status is BeneficiaryStatus.Deceased or BeneficiaryStatus.Left)
            {
                warnings = await LendingWarnings.ForMemberAsync(db, blockers, oldHead, status, currentUser, timeProvider, ct); // LR-FIX-1
            }
        }

        // 2nd save: the new head, everyone's relation to them, the family name, the event.
        Result madeHead2 = newHead.MakeHead();
        if (madeHead2.IsFailure)
        {
            return madeHead2.Error;
        }

        foreach (Beneficiary m in active.Where(m => m.Id != newHead.Id && m.Id != oldHead?.Id))
        {
            (FamilyRelation relation, string? other) = relations[m.Id];
            m.SetRelation(relation, other);
        }

        if (command.UpdateFamilyName)
        {
            Result renamed = family.Rename(newHead.FullNameAr);
            if (renamed.IsFailure)
            {
                return Result.Failure<IReadOnlyList<string>>(renamed.Error);
            }

        }

        EnumInput.TryParseDefined(command.ReasonKind, out FamilyReasonKind reasonKind);
        Result<FamilyEvent> familyEvent1 = FamilyEvent.Record(
            family.Id, FamilyEventKind.HeadChanged, reasonKind, command.ReasonText,
            RestructureRules.Json(new
            {
                fromHead = oldHead is null ? null : RestructureRules.Ref(oldHead),
                toHead = RestructureRules.Ref(newHead),
                oldHeadStatus = outcome.ToString(),
                relationsBefore = before,
                relationsAfter = active.Select(m => new { m.Id, m.BeneficiaryNumber, relation = m.Relation.ToString() }).ToList(),
                familyNameBefore,
                familyNameAfter = family.NameAr,
            }),
            RestructureRules.Actor(currentUser), timeProvider.GetUtcNow().UtcDateTime).AddTo(db.FamilyEvents);
        if (familyEvent1.IsFailure)
        {
            return Result.Failure<IReadOnlyList<string>>(familyEvent1.Error);
        }

        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, family.Id, ct); // an old head who died or left leaves the count
        return Result.Success(warnings);
    }
}

internal sealed class MoveBeneficiariesValidator : AbstractValidator<MoveBeneficiariesCommand>
{
    public MoveBeneficiariesValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.BeneficiaryIds).NotEmpty().WithMessage("اختر فردًا واحدًا على الأقل.")
            .Must(ids => ids is null || ids.Distinct().Count() == ids.Count).WithMessage("الأفراد مكررون.");
        RuleFor(c => c.Target).NotNull()
            .Must(t => t is null || ExactlyOneTarget(t))
            .WithMessage("اختر مستفيدًا قائمًا أو مستفيدًا جديدًا، لا الاثنين.");
        When(c => c.Target?.NewFamily is not null, () =>
        {
            RuleFor(c => c.Target.NewFamily!.NameAr).NotEmpty().MaximumLength(150);
            RuleFor(c => c.Target.NewFamily!.Phone).MaximumLength(30);
            RuleFor(c => c.Target.NewFamily!.Address).MaximumLength(300);
            RuleFor(c => c.Target.NewFamily!.DeclaredHouseholdSize).InclusiveBetween(1, 50).When(c => c.Target.NewFamily!.DeclaredHouseholdSize is not null).WithMessage("عدد الأفراد المُعلن من 1 إلى 50."); // FC-FIX-1 (M1)
            RuleFor(c => c.Target.NewFamily!.Notes).MaximumLength(1000);
            RuleFor(c => c.Target.NewFamily!.IncomeSources).MaximumLength(Family.IncomeSourcesMax);
            RuleFor(c => c.Target.NewFamily!.MonthlyIncome).GreaterThanOrEqualTo(0).PrecisionScale(12, 2, true);
            RuleFor(c => c.Target.NewFamily!.CaseTypeIds).NotNull().Must(ids => ids is { Count: >= 1 and <= FamilyClassification.MaxCaseTypes } && ids.Distinct().Count() == ids.Count)
                .WithMessage($"عدد أنواع الحالة من 1 إلى {FamilyClassification.MaxCaseTypes}، دون تكرار.");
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
/// Inventory.Families.Restructure (plan §4.4): move members to an existing family, or split them into a new one
/// (a new <c>BEN_</c> number). The moved members keep their <c>BEN_FAM_</c> numbers. The source family is never left
/// without an active head. (REVIEW-2026-12 M1: no event is published - the sponsorship engine refuses a move while a moved member has a live need.)
/// </summary>
internal sealed class MoveBeneficiariesHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, IEnumerable<IFamilyRestructureBlockerProbe> probes,
    IEnumerable<Beneficiaries.Contracts.Needs.INeedUsageProbe> needProbes)
    : ICommandHandler<MoveBeneficiariesCommand, MoveResult>
{
    /// <summary>What refuses moving a person out, in this order: lent units he holds (LR R1), a live sponsorship need of his
    /// own (SPN) - each names the people.</summary>
    private static readonly (string Code, Func<IEnumerable<string>, Error> Error)[] MoveBlockers =
    [
        (FamilyRestructureBlockerCodes.OpenLending, FamilyErrors.HasOpenLendings),
        (FamilyRestructureBlockerCodes.OpenSponsorshipNeed, FamilyErrors.HasOpenSponsorshipNeeds),
    ];

    public async Task<Result<MoveResult>> HandleAsync(MoveBeneficiariesCommand command, CancellationToken ct = default)
    {
        Guid? existingId = command.Target.ExistingFamilyId;
        await RestructureRules.LockFamiliesAsync(db, existingId is Guid t ? [command.FamilyId, t] : [command.FamilyId], ct);
        Family? source = await db.Families.FirstOrDefaultAsync(b => b.Id == command.FamilyId, ct);
        if (source is null)
        {
            return Result.Failure<MoveResult>(FamilyErrors.NotFound);
        }

        if (source.MergedIntoId is not null)
        {
            return Result.Failure<MoveResult>(FamilyErrors.AlreadyMerged);
        }

        List<Beneficiary> active = await db.Beneficiaries.Where(m => m.FamilyId == source.Id && m.Status == BeneficiaryStatus.Active).ToListAsync(ct);
        List<Beneficiary> moved = [.. active.Where(m => command.BeneficiaryIds.Contains(m.Id))];
        if (moved.Count != command.BeneficiaryIds.Count)
        {
            return Result.Failure<MoveResult>(FamilyErrors.MembersInvalid);
        }

        // The target: an existing active family (with an active head), or the new family's head among the moved members.
        Family? target = null;
        Beneficiary? targetHead = null;
        Guid? splitHeadId = command.Target.NewFamily?.HeadMemberId;
        if (existingId is Guid targetId)
        {
            if (targetId == source.Id)
            {
                return Result.Failure<MoveResult>(FamilyErrors.SameFamily);
            }

            target = await db.Families.FirstOrDefaultAsync(b => b.Id == targetId, ct);
            if (target is null)
            {
                return Result.Failure<MoveResult>(FamilyErrors.NotFound);
            }

            if (target.MergedIntoId is not null)
            {
                return Result.Failure<MoveResult>(FamilyErrors.AlreadyMerged);
            }

            if (!target.IsActive)
            {
                return Result.Failure<MoveResult>(FamilyErrors.TargetInactive);
            }

            targetHead = await db.Beneficiaries.FirstOrDefaultAsync(m => m.FamilyId == targetId && m.IsHead && m.Status == BeneficiaryStatus.Active, ct);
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
        Beneficiary? sourceHead = active.FirstOrDefault(m => m.IsHead);
        bool headMoves = sourceHead is not null && moved.Contains(sourceHead);
        Beneficiary? sourceNewHead = null;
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

            if ((await RestructureRules.BlockersAsync(probes, source.Id, ct)).Any(b => b.Code == FamilyRestructureBlockerCodes.OpenLoan))
            {
                return Result.Failure<MoveResult>(FamilyErrors.MemberHasOpenLoan);
            }
        }
        else if (command.SourceNewHeadId is not null)
        {
            return Result.Failure<MoveResult>(FamilyErrors.NewHeadInvalid);
        }

        // LR (owner review R1): a person holding lent units can't move - the units are the household's; return them first.
        // RVF-LOW (A4): one call per probe for every moved person first; only a probe that finds something is asked again
        // per person, to name the holders.
        List<Guid> movedIds = [.. moved.Select(m => m.Id)];
        foreach ((string code, Func<IEnumerable<string>, Error> error) in MoveBlockers)
        {
            List<IFamilyRestructureBlockerProbe> holding = [];
            foreach (IFamilyRestructureBlockerProbe probe in probes)
            {
                if ((await probe.CountForMembersAsync(source.Id, movedIds, ct)).Any(b => b.Code == code && b.Count > 0))
                {
                    holding.Add(probe);
                }
            }

            List<string> holders = [];
            foreach (Beneficiary m in holding.Count == 0 ? Enumerable.Empty<Beneficiary>() : moved)
            {
                foreach (IFamilyRestructureBlockerProbe probe in holding)
                {
                    if ((await probe.CountForMembersAsync(source.Id, [m.Id], ct)).Any(b => b.Code == code && b.Count > 0))
                    {
                        holders.Add(m.FullNameAr);
                        break;
                    }
                }
            }

            if (holders.Count > 0)
            {
                return Result.Failure<MoveResult>(error(holders));
            }
        }

        // NWF N2 (D24): a moved person's Draft need that waits on a Draft document would strand that document on this family.
        List<string> needHolders = await RestructureRules.NeedDocumentHoldersAsync(
            db, needProbes, db.Needs.Where(n => n.FamilyId == source.Id && n.BeneficiaryId != null && movedIds.Contains(n.BeneficiaryId.Value)), currentUser.HasHealth(), ct);
        if (needHolders.Count > 0)
        {
            return Result.Failure<MoveResult>(FamilyErrors.HasOpenNeedDocuments(needHolders));
        }

        // A split's new family: the family-create checks, then its row.
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        if (command.Target.NewFamily is NewFamilyInput nf)
        {
            Result check = await FamilyClassification.CheckAsync(db, nf.CaseTypeIds, nf.PriorityId, null, null, ct);
            if (check.IsSuccess)
            {
                check = await FamilyIncomeRules.CheckAsync(db, nf.IncomeStatusId, null, ct);
            }

            // RVF-LOW (A5, D6): a split family gets an address - the one given, else the source family's, checked like the
            // create path (an inactive place the source already has may stay: the source is the "current"). A source
            // registered before D6 with no governorate and no address given still splits, without one - the split form
            // offers no address, and refusing would leave such a household impossible to split (deviation D-6).
            bool addressGiven = nf.GovernorateId is not null || nf.CenterId is not null || nf.VillageId is not null;
            Guid? governorateId = addressGiven ? nf.GovernorateId : source.GovernorateId;
            Guid? centerId = addressGiven ? nf.CenterId : source.CenterId;
            Guid? villageId = addressGiven ? nf.VillageId : source.VillageId;
            if (check.IsSuccess && addressGiven && governorateId is null)
            {
                check = Result.Failure(CaseDataErrors.GovernorateRequired);
            }

            if (check.IsSuccess)
            {
                check = await FamilyAddress.CheckAsync(db, governorateId, centerId, villageId, source, ct);
            }

            if (check.IsFailure)
            {
                return Result.Failure<MoveResult>(check.Error);
            }

            string number = await DocumentNumbering.NextAsync(db, Family.NumberSequence, Family.NumberPrefix, Family.NumberWidth, ct);
            Result<Family> created = Family.Create(
                number, nf.NameAr, nf.Phone, nf.PriorityId, nf.DeclaredHouseholdSize, nf.Address, nf.Notes, today,
                nf.IncomeStatusId, nf.MonthlyIncome, nf.IncomeSources).AddTo(db.Families);
            if (created.IsFailure)
            {
                return created.Error;
            }

            target = created.Value!;
            target.SetAddress(governorateId, centerId, villageId);
            Result caseTypes = await FamilyClassification.SetCaseTypesAsync(db, target.Id, nf.CaseTypeIds, ct);
            if (caseTypes.IsFailure)
            {
                return caseTypes.Error;
            }

            await db.SaveChangesAsync(ct);
        }

        // FC A2 (F8): both families' keys (0x424C) BEFORE the person keys - the order every writer uses (family → person).
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(source.Id), FamilyLinkLock.KeyFor(target!.Id)], ct);
        await AdvisoryLock.AcquireXactAsync(db, [.. moved.Select(m => BeneficiaryLinkLock.KeyFor(m.Id))], ct);
        var before = moved.Select(m => new { m.Id, m.BeneficiaryNumber, relation = m.Relation.ToString() }).ToList();

        // 1st save: every moved member leaves (a moving head steps down) - no family holds two active heads at any point.
        foreach (Beneficiary m in moved)
        {
            (FamilyRelation relation, string? other) = m.Id == splitHeadId ? (FamilyRelation.Other, "رب الأسرة الجديدة") : relations[m.Id];
            Result movedTo2 = m.MoveTo(target!.Id, relation, other);
            if (movedTo2.IsFailure)
            {
                return movedTo2.Error;
            }

        }

        await db.SaveChangesAsync(ct);

        // 2nd save: the new heads, the relations to them, the events and the outbox row.
        if (moved.FirstOrDefault(m => m.Id == splitHeadId) is Beneficiary splitHead)
        {
            Result splitHeadMade = splitHead.MakeHead();
            if (splitHeadMade.IsFailure)
            {
                return splitHeadMade.Error;
            }
        }

        if (sourceNewHead is not null)
        {
            Result madeHead = sourceNewHead.MakeHead();
            if (madeHead.IsFailure)
            {
                return madeHead.Error;
            }

            foreach (Beneficiary m in active.Where(m => !moved.Contains(m) && m.Id != sourceNewHead.Id))
            {
                (FamilyRelation relation, string? other) = sourceRelations![m.Id];
                m.SetRelation(relation, other);
            }
        }

        EnumInput.TryParseDefined(command.ReasonKind, out FamilyReasonKind reasonKind);
        Guid? actor = RestructureRules.Actor(currentUser);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        bool split = command.Target.NewFamily is not null;
        object payload(Family other) => new
        {
            members = moved.Select(m => new { m.Id, m.BeneficiaryNumber, m.FullNameAr, relationAfter = m.Relation.ToString() }).ToList(),
            relationsBefore = before,
            otherFamily = new { id = other.Id, number = other.FamilyNumber, fullNameAr = other.NameAr },
            sourceHeadChanged = headMoves,
            sourceNewHead = sourceNewHead is null ? null : RestructureRules.Ref(sourceNewHead),
        };
        Result<FamilyEvent> sourceEventResult = FamilyEvent.Record(
            source.Id, split ? FamilyEventKind.Split : FamilyEventKind.MembersMovedOut, reasonKind, command.ReasonText,
            RestructureRules.Json(payload(target!)), actor, now).AddTo(db.FamilyEvents);
        if (sourceEventResult.IsFailure)
        {
            return sourceEventResult.Error;
        }

        FamilyEvent sourceEvent = sourceEventResult.Value!;
        Result<FamilyEvent> familyEvent2 = FamilyEvent.Record(
            target!.Id, FamilyEventKind.MembersMovedIn, reasonKind, command.ReasonText, RestructureRules.Json(payload(source)), actor, now).AddTo(db.FamilyEvents);
        if (familyEvent2.IsFailure)
        {
            return familyEvent2.Error;
        }

        if (headMoves)
        {
            Result<FamilyEvent> familyEvent3 = FamilyEvent.Record(
                source.Id, FamilyEventKind.HeadChanged, reasonKind, command.ReasonText,
                RestructureRules.Json(new
                {
                    fromHead = RestructureRules.Ref(sourceHead!),
                    toHead = RestructureRules.Ref(sourceNewHead!),
                    oldHeadStatus = "MovedOut",
                    relationsAfter = active.Where(m => !moved.Contains(m)).Select(m => new { m.Id, m.BeneficiaryNumber, relation = m.Relation.ToString() }).ToList(),
                }),
                actor, now).AddTo(db.FamilyEvents);
            if (familyEvent3.IsFailure)
            {
                return familyEvent3.Error;
            }

        }

        await db.SaveChangesAsync(ct);
        await CaseDataLifecycle.FollowPeopleAsync(db, [.. moved.Select(m => m.Id)], source.Id, target.Id, ct); // FC A3
        return Result.Success(new MoveResult(target.Id, target.FamilyNumber));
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
/// Inventory.Families.Restructure (plan §4.5): every active member of the source moves into the target (the source's
/// head becomes an ordinary member). The source is never deleted: inactive, <c>MergedIntoId</c> set, its history (its
/// distributions, meals, payments, its deceased or departed members) stays on it. Refused while anything would be
/// stranded on an inactive family (<see cref="IFamilyRestructureBlockerProbe"/>). Sponsorships follow through
/// <see cref="FamilyMerged"/>.
/// </summary>
internal sealed class MergeFamilyHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, IEnumerable<IFamilyRestructureBlockerProbe> probes,
    IEnumerable<Beneficiaries.Contracts.Needs.INeedUsageProbe> needProbes)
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
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        Family? source = await db.Families.FirstOrDefaultAsync(b => b.Id == command.FamilyId, ct);
        Family? target = await db.Families.FirstOrDefaultAsync(b => b.Id == command.IntoFamilyId, ct);
        if (source is null || target is null)
        {
            return Result.Failure(FamilyErrors.NotFound);
        }

        if (source.MergedIntoId is not null || target.MergedIntoId is not null)
        {
            return Result.Failure(FamilyErrors.AlreadyMerged);
        }

        if (!target.IsActive)
        {
            return Result.Failure(FamilyErrors.TargetInactive);
        }

        if (!await db.Beneficiaries.AnyAsync(m => m.FamilyId == target.Id && m.IsHead && m.Status == BeneficiaryStatus.Active, ct))
        {
            return Result.Failure(FamilyErrors.NoActiveHead);
        }

        IReadOnlyList<FamilyRestructureBlocker> blockers = await RestructureRules.BlockersAsync(probes, source.Id, ct);
        if (blockers.Count > 0)
        {
            object[] rows = [.. blockers.Select(b => (object)new { code = b.Code, moduleAr = b.ModuleAr, kindAr = b.KindAr, count = b.Count })];
            return blockers.Any(b => b.Code == FamilyRestructureBlockerCodes.OpenLoan)
                ? Result.Failure(FamilyErrors.MergeOpenLoan with { Extensions = new Dictionary<string, object?> { ["blockers"] = rows } })
                : Result.Failure(FamilyErrors.MergePendingDocuments(string.Join("، ", blockers.Select(b => $"{b.KindAr}: {b.Count}")), rows));
        }

        // NWF N2 (D24): every Draft need of the source moves with the merge; one waiting on a Draft document refuses it.
        List<string> needHolders = await RestructureRules.NeedDocumentHoldersAsync(db, needProbes, db.Needs.Where(n => n.FamilyId == source.Id), currentUser.HasHealth(), ct);
        if (needHolders.Count > 0)
        {
            return Result.Failure(FamilyErrors.HasOpenNeedDocuments(needHolders));
        }

        List<Beneficiary> moved = await db.Beneficiaries.Where(m => m.FamilyId == source.Id && m.Status == BeneficiaryStatus.Active).ToListAsync(ct);
        Dictionary<Guid, (FamilyRelation Relation, string? Other)>? relations = RestructureRules.Match(command.Relations, [.. moved.Select(m => m.Id)]);
        if (relations is null)
        {
            return Result.Failure(FamilyErrors.RelationsIncomplete);
        }

        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(source.Id), FamilyLinkLock.KeyFor(target.Id)], ct); // FC A2 (F8)
        await AdvisoryLock.AcquireXactAsync(db, [.. moved.Select(m => BeneficiaryLinkLock.KeyFor(m.Id))], ct);
        var before = moved.Select(m => new { m.Id, m.BeneficiaryNumber, m.FullNameAr, relation = m.Relation.ToString(), m.IsHead }).ToList();
        foreach (Beneficiary m in moved)
        {
            (FamilyRelation relation, string? other) = relations[m.Id];
            Result movedTo = m.MoveTo(target.Id, relation, other);
            if (movedTo.IsFailure)
            {
                return movedTo.Error;
            }

        }

        Result merged = source.MarkMergedInto(target.Id, OrganizationCalendar.Today(timeProvider));
        if (merged.IsFailure)
        {
            return merged.Error;
        }

        EnumInput.TryParseDefined(command.ReasonKind, out FamilyReasonKind reasonKind);
        Guid? actor = RestructureRules.Actor(currentUser);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        var members = moved.Select(m => new { m.Id, m.BeneficiaryNumber, m.FullNameAr, relationAfter = m.Relation.ToString() }).ToList();
        Result<FamilyEvent> sourceEventResult = FamilyEvent.Record(
            source.Id, FamilyEventKind.MergedInto, reasonKind, command.ReasonText,
            RestructureRules.Json(new { otherFamily = new { id = target.Id, number = target.FamilyNumber, fullNameAr = target.NameAr }, members, relationsBefore = before }),
            actor, now).AddTo(db.FamilyEvents);
        if (sourceEventResult.IsFailure)
        {
            return sourceEventResult.Error;
        }

        FamilyEvent sourceEvent = sourceEventResult.Value!;
        Result<FamilyEvent> familyEvent4 = FamilyEvent.Record(
            target.Id, FamilyEventKind.MergedFrom, reasonKind, command.ReasonText,
            RestructureRules.Json(new { otherFamily = new { id = source.Id, number = source.FamilyNumber, fullNameAr = source.NameAr }, members, relationsBefore = before }),
            actor, now).AddTo(db.FamilyEvents);
        if (familyEvent4.IsFailure)
        {
            return familyEvent4.Error;
        }

        db.Outbox().Enqueue(new FamilyMerged(Guid.CreateVersion7(), timeProvider.GetUtcNow(), sourceEvent.Id, source.Id, target.Id));
        await db.SaveChangesAsync(ct);
        await CaseDataLifecycle.MergeFamilyNeedsAsync(db, source.Id, target.Id, ct); // RVF: the family's own open needs follow it
        await CaseDataLifecycle.FollowPeopleAsync(db, [.. moved.Select(m => m.Id)], source.Id, target.Id, ct); // FC A3
        return Result.Success();
    }
}

internal sealed class GetFamilyRestructureBlockersHandler(BeneficiariesDbContext db, IEnumerable<IFamilyRestructureBlockerProbe> probes)
    : IQueryHandler<GetFamilyRestructureBlockersQuery, IReadOnlyList<FamilyRestructureBlocker>>
{
    public async Task<Result<IReadOnlyList<FamilyRestructureBlocker>>> HandleAsync(GetFamilyRestructureBlockersQuery query, CancellationToken ct = default) =>
        !await db.Families.AnyAsync(b => b.Id == query.FamilyId, ct)
            ? Result.Failure<IReadOnlyList<FamilyRestructureBlocker>>(FamilyErrors.NotFound)
            : Result.Success(await RestructureRules.BlockersAsync(probes, query.FamilyId, ct));
}

/// <summary>Inventory.Families.View (plan §2.4) «سجل الأسرة» - newest first, with the actor's name (one directory call).</summary>
internal sealed class GetFamilyEventsHandler(BeneficiariesDbContext db, IEmployeeDirectory employees)
    : IQueryHandler<GetFamilyEventsQuery, IReadOnlyList<FamilyEventDto>>
{
    public async Task<Result<IReadOnlyList<FamilyEventDto>>> HandleAsync(GetFamilyEventsQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AnyAsync(b => b.Id == query.FamilyId, ct))
        {
            return Result.Failure<IReadOnlyList<FamilyEventDto>>(FamilyErrors.NotFound);
        }

        List<FamilyEvent> events = await db.FamilyEvents.AsNoTracking()
            .Where(e => e.FamilyId == query.FamilyId).OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id).ToListAsync(ct);
        Guid[] actorIds = [.. events.Select(e => e.ActorId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> names = actorIds.Length == 0 ? [] : (await employees.GetAsync(actorIds, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
        return Result.Success<IReadOnlyList<FamilyEventDto>>([.. events.Select(e => new FamilyEventDto(
            e.Id, e.Kind.ToString(), FamilyLabels.KindAr(e.Kind), e.ReasonKind.ToString(), FamilyLabels.ReasonAr(e.ReasonKind), e.ReasonText,
            JsonDocument.Parse(e.Payload).RootElement.Clone(), e.ActorId,
            e.ActorId is Guid a ? names.GetValueOrDefault(a) : null, e.AtUtc,
            FamilyLabels.IsLending(e.Kind) ? "lending" : "structure", FamilyLabels.IsLending(e.Kind) ? "الإعارة" : "الهيكل"))]);
    }
}
