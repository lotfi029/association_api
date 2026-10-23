using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>
/// FAM-A2 (plan §2.2, §3, §4.2): the one place a family member's input is validated, checked and written - family create
/// (the head and the optional members) and the member endpoints both go through it.
/// <list type="bullet">
/// <item><b>National id (O3, plan §3.1):</b> stored normalised (<see cref="EgyptianNationalId.Normalize"/>) and unique across
/// every member of every family, whatever their status. A clash is 409 <c>FamilyMember.NationalIdTaken</c> naming the
/// person, their relation and their family. The check-then-insert is serialised per id by an advisory lock
/// (<see cref="NationalIdLock"/>), so two concurrent registrations of one id can't both pass; the unique index
/// <c>UX_FamilyMembers_NationalId</c> stays the backstop. A malformed id is still only a warning (FR-BEN-005).</item>
/// <item><b>Lookups:</b> education, work and health statuses exist (400) and a newly given one is active (409); one a member
/// already holds may stay (the BS-A2 rule).</item>
/// <item><b>Health (plan §6):</b> the health fields are applied only when the caller holds
/// <c>Inventory.Beneficiaries.Members.Health</c> - otherwise they are ignored and the stored values stay.</item>
/// </list>
/// </summary>
internal static class FamilyMemberInputs
{
    public const int MaxMembersPerRequest = 30;

    public static void Rules<T>(AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, FamilyMemberInput>> member, bool genderRequired)
        where T : class =>
        // A null child is skipped by SetValidator; NotNull reports it.
        v.RuleFor(member).NotNull().WithMessage("بيانات الفرد مطلوبة.")
            .SetValidator(genderRequired ? new NewFamilyMemberInputValidator() : new EditedFamilyMemberInputValidator());

    public static bool TryRelation(string? value, out FamilyRelation relation) => EnumInput.TryParseDefined(value, out relation);
}

/// <summary>The member rules. Two parameterless subclasses, because the module's validator scan registers every concrete
/// validator in DI: a new member needs a gender; an edit may leave it empty (a migrated member can have none).</summary>
internal abstract class FamilyMemberInputValidator : AbstractValidator<FamilyMemberInput>
{
    protected FamilyMemberInputValidator(bool genderRequired)
    {
        RuleFor(m => m.FullNameAr).NotEmpty().WithMessage("اسم الفرد مطلوب.").MaximumLength(150);
        RuleFor(m => m.Relation).Must(r => FamilyMemberInputs.TryRelation(r, out _)).WithMessage("صلة القرابة غير صالحة.");
        RuleFor(m => m.RelationOther).NotEmpty().WithMessage("اكتب صلة القرابة عند اختيار «أخرى».")
            .When(m => FamilyMemberInputs.TryRelation(m.Relation, out FamilyRelation r) && r == FamilyRelation.Other);
        RuleFor(m => m.RelationOther).MaximumLength(60);
        if (genderRequired)
        {
            RuleFor(m => m.Gender).NotEmpty().WithMessage("النوع مطلوب.");
        }

        RuleFor(m => m.Gender).Must(g => g is null || EnumInput.TryParseDefined(g, out Gender _)).WithMessage("النوع غير صالح.");
        RuleFor(m => m.NationalId).MaximumLength(30);
        RuleFor(m => m.Phone).MaximumLength(30);
        RuleFor(m => m.EducationDetail).MaximumLength(100);
        RuleFor(m => m.Occupation).MaximumLength(100);
        RuleFor(m => m.HealthNotes).MaximumLength(500);
        RuleFor(m => m.Notes).MaximumLength(1000);
    }
}

internal sealed class NewFamilyMemberInputValidator() : FamilyMemberInputValidator(genderRequired: true);

internal sealed class EditedFamilyMemberInputValidator() : FamilyMemberInputValidator(genderRequired: false);

/// <summary>FAM-A2: serialises the national-id check-then-insert per normalised id (an FNV-1a hash under tag 0x464E "FN" -
/// the <c>BeneficiaryLinkLock</c> key shape). Taken before the check, in the command's transaction.</summary>
internal static class NationalIdLock
{
    private const long NamespaceTag = 0x464E;

    public static long KeyFor(string normalisedNationalId)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in normalisedNationalId)
        {
            hash = (hash ^ c) * 1099511628211UL;
        }

        return (NamespaceTag << 48) | (long)(hash & 0x0000_FFFF_FFFF_FFFFUL);
    }
}

internal static class FamilyMemberWriter
{
    /// <summary>Plan §3.1: 409 when any OTHER member (any family, any status) holds <paramref name="nationalId"/>.</summary>
    public static async Task<Result> CheckNationalIdAsync(BeneficiariesDbContext db, string? nationalId, Guid? exceptMemberId, CancellationToken ct)
    {
        if (nationalId is null)
        {
            return Result.Success();
        }

        await AdvisoryLock.AcquireXactAsync(db, [NationalIdLock.KeyFor(nationalId)], ct);
        var holder = await db.FamilyMembers.AsNoTracking()
            .Where(m => m.NationalId == nationalId && (exceptMemberId == null || m.Id != exceptMemberId))
            .Join(db.Beneficiaries, m => m.FamilyId, b => b.Id, (m, b) => new
            {
                m.MemberNumber,
                m.FullNameAr,
                m.Relation,
                m.RelationOther,
                b.Id,
                b.BeneficiaryNumber,
                FamilyName = b.FullNameAr,
            })
            .FirstOrDefaultAsync(ct);
        if (holder is null)
        {
            return Result.Success();
        }

        string headName = await db.FamilyMembers.AsNoTracking()
            .Where(m => m.FamilyId == holder.Id && m.IsHead && m.Status == MemberStatus.Active)
            .Select(m => m.FullNameAr)
            .FirstOrDefaultAsync(ct) ?? "—";
        return Result.Failure(FamilyMemberErrors.NationalIdTaken(
            holder.MemberNumber, holder.FullNameAr, FamilyLabels.RelationAr(holder.Relation, holder.RelationOther),
            holder.BeneficiaryNumber, holder.FamilyName, headName));
    }

    /// <summary>Education, work and (when <paramref name="health"/>) health statuses: exist (400), and a newly given one is
    /// active (409) - an unchanged one may stay inactive.</summary>
    public static async Task<Result> CheckLookupsAsync(
        BeneficiariesDbContext db, FamilyMemberInput input, FamilyMember? current, bool health, CancellationToken ct)
    {
        if (input.EducationStatusId is Guid e)
        {
            bool? active = await db.EducationStatuses.Where(x => x.Id == e).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
            if (active is null)
            {
                return Result.Failure(FamilyMemberErrors.EducationStatusNotFound);
            }

            if (active == false && e != current?.EducationStatusId)
            {
                return Result.Failure(FamilyMemberErrors.LookupInactive);
            }
        }

        if (input.WorkStatusId is Guid w)
        {
            bool? active = await db.WorkStatuses.Where(x => x.Id == w).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
            if (active is null)
            {
                return Result.Failure(FamilyMemberErrors.WorkStatusNotFound);
            }

            if (active == false && w != current?.WorkStatusId)
            {
                return Result.Failure(FamilyMemberErrors.LookupInactive);
            }
        }

        if (health && input.HealthStatusId is Guid h)
        {
            bool? active = await db.HealthStatuses.Where(x => x.Id == h).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
            if (active is null)
            {
                return Result.Failure(FamilyMemberErrors.HealthStatusNotFound);
            }

            if (active == false && h != current?.HealthStatusId)
            {
                return Result.Failure(FamilyMemberErrors.LookupInactive);
            }
        }

        return Result.Success();
    }

    /// <summary>A new member of <paramref name="familyId"/>, numbered from <c>ben_fam_number_seq</c>. The caller has checked
    /// the input (national id, lookups). A head is always «رب الأسرة».</summary>
    public static async Task<FamilyMember> AddAsync(
        BeneficiariesDbContext db, Guid familyId, FamilyMemberInput input, bool isHead, bool health, DateOnly today, CancellationToken ct)
    {
        string number = await DocumentNumbering.NextAsync(db, "ben_fam_number_seq", FamilyMember.NumberPrefix, FamilyMember.NumberWidth, ct);
        FamilyMemberInputs.TryRelation(input.Relation, out FamilyRelation relation);
        var member = FamilyMember.Create(
            familyId, number, input.FullNameAr, relation, input.RelationOther, isHead, ParseGender(input.Gender), input.NationalId,
            input.DateOfBirth, input.Phone, input.IsOrphan, input.Notes, today);
        member.SetEducationAndWork(input.EducationStatusId, input.EducationDetail, input.WorkStatusId, input.Occupation);
        if (health)
        {
            member.SetHealth(input.HealthStatusId, input.HasDisability ?? false, input.HealthNotes);
        }

        db.FamilyMembers.Add(member);
        return member;
    }

    public static Gender? ParseGender(string? value) => EnumInput.TryParseDefined(value, out Gender g) ? g : null;

    /// <summary>FAM-A5 (F1): the one check before a member is recorded Deceased or Left (the member status change and the
    /// old head in a head change) - 409 <c>FamilyMember.HasLiveSponsorship</c> while any
    /// <see cref="IFamilyMemberUsageProbe.LiveAsync"/> returns a document. Takes the member's link key EXCLUSIVELY first (the
    /// member delete's order): a sponsorship being linked to the member holds it shared until it commits, so it either
    /// lands before this read or its <see cref="FamilyMemberLinkGuard"/> waits and then sees the new status.</summary>
    public static async Task<Result> CheckNoLiveUsageAsync(
        BeneficiariesDbContext db, IEnumerable<IFamilyMemberUsageProbe> probes, Guid memberId, CancellationToken ct)
    {
        await AdvisoryLock.AcquireXactAsync(db, [FamilyMemberLinkLock.KeyFor(memberId)], ct);
        List<LiveMemberUsage> live = [];
        foreach (IFamilyMemberUsageProbe probe in probes)
        {
            live.AddRange(await probe.LiveAsync(memberId, ct));
        }

        if (live.Count == 0)
        {
            return Result.Success();
        }

        string usageAr = string.Join("، ", live.Select(u => $"{u.KindAr}: {u.Numbers.Count} ({string.Join("، ", u.Numbers)})"));
        return Result.Failure(FamilyMemberErrors.HasLiveSponsorship(
            usageAr, [.. live.Select(u => (object)new { moduleAr = u.ModuleAr, kindAr = u.KindAr, count = u.Numbers.Count, numbers = u.Numbers })]));
    }
}

/// <summary>FAM-A2: the one member read shape (plan §6). Health fields only when <paramref name="health"/>.</summary>
internal static class FamilyMemberRead
{
    public static async Task<IReadOnlyList<FamilyMemberDto>> ForFamilyAsync(
        BeneficiariesDbContext db, Guid familyId, bool health, DateOnly today, CancellationToken ct)
    {
        List<FamilyMember> members = await db.FamilyMembers.AsNoTracking()
            .Where(m => m.FamilyId == familyId)
            .OrderBy(m => m.Status).ThenByDescending(m => m.IsHead).ThenByDescending(m => m.IsOrphan).ThenBy(m => m.MemberNumber)
            .ToListAsync(ct);
        Guid[] lookupIds = [.. members.SelectMany(m => new[] { m.EducationStatusId, m.WorkStatusId, m.HealthStatusId }).OfType<Guid>().Distinct()];
        var names = (await db.EducationStatuses.Where(x => lookupIds.Contains(x.Id)).Select(x => new { x.Id, x.NameAr })
                .Concat(db.WorkStatuses.Where(x => lookupIds.Contains(x.Id)).Select(x => new { x.Id, x.NameAr }))
                .Concat(db.HealthStatuses.Where(x => lookupIds.Contains(x.Id)).Select(x => new { x.Id, x.NameAr }))
                .ToListAsync(ct))
            .ToDictionary(x => x.Id, x => x.NameAr);
        LookupRef? Ref(Guid? id) => id is Guid g && names.TryGetValue(g, out string? n) ? new LookupRef(g, n) : null;

        return [.. members.Select(m => new FamilyMemberDto(
            m.Id, m.FamilyId, m.MemberNumber, m.FullNameAr, m.Relation.ToString(), m.RelationAr, m.RelationOther, m.IsHead,
            m.Gender?.ToString(), m.NationalId, m.NationalId is not null && EgyptianNationalId.TryParse(m.NationalId, today, out _),
            m.DateOfBirth, AgeAt(m.DateOfBirth, today), m.Phone, m.IsOrphan, Ref(m.EducationStatusId), m.EducationDetail,
            Ref(m.WorkStatusId), m.Occupation,
            health ? Ref(m.HealthStatusId) : null, health ? m.HasDisability : null, health ? m.HealthNotes : null,
            m.Status.ToString(), FamilyLabels.StatusAr(m.Status), m.StatusDate, m.StatusReason, m.Notes))];
    }

    public static int? AgeAt(DateOnly? dateOfBirth, DateOnly today)
    {
        if (dateOfBirth is not DateOnly dob)
        {
            return null;
        }

        int age = today.Year - dob.Year;
        return today < dob.AddYears(age) ? age - 1 : age;
    }
}

internal sealed class GetFamilyMembersHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetFamilyMembersQuery, IReadOnlyList<FamilyMemberDto>>
{
    public async Task<Result<IReadOnlyList<FamilyMemberDto>>> HandleAsync(GetFamilyMembersQuery query, CancellationToken ct = default)
    {
        if (!await db.Beneficiaries.AnyAsync(b => b.Id == query.FamilyId, ct))
        {
            return Result.Failure<IReadOnlyList<FamilyMemberDto>>(BeneficiaryErrors.NotFound);
        }

        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        return Result.Success(await FamilyMemberRead.ForFamilyAsync(db, query.FamilyId, health, OrganizationCalendar.Today(timeProvider), ct));
    }
}

internal sealed class AddFamilyMemberValidator : AbstractValidator<AddFamilyMemberCommand>
{
    public AddFamilyMemberValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        FamilyMemberInputs.Rules(this, c => c.Member, genderRequired: true);
    }
}

/// <summary>Inventory.Beneficiaries.Update - a new non-head member (a second head is never added here: 400
/// <c>FamilyMember.RelationHeadNotAllowed</c>). FAM-A5 (F2): never to a merged family (409 <c>Family.AlreadyMerged</c>).</summary>
internal sealed class AddFamilyMemberHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<AddFamilyMemberCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddFamilyMemberCommand command, CancellationToken ct = default)
    {
        var family = await db.Beneficiaries.Where(b => b.Id == command.FamilyId).Select(b => new { b.MergedIntoId }).FirstOrDefaultAsync(ct);
        if (family is null)
        {
            return Result.Failure<Guid>(BeneficiaryErrors.NotFound);
        }

        // FAM-A5 (F2): a merged family is inactive for good - a member added to it would be stranded.
        if (family.MergedIntoId is not null)
        {
            return Result.Failure<Guid>(FamilyErrors.AlreadyMerged);
        }

        FamilyMemberInputs.TryRelation(command.Member.Relation, out FamilyRelation relation);
        if (relation == FamilyRelation.Head)
        {
            return Result.Failure<Guid>(FamilyMemberErrors.RelationHeadNotAllowed);
        }

        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        string? nationalId = EgyptianNationalId.Normalize(command.Member.NationalId);
        Result check = await FamilyMemberWriter.CheckNationalIdAsync(db, nationalId, null, ct);
        if (check.IsSuccess)
        {
            check = await FamilyMemberWriter.CheckLookupsAsync(db, command.Member, null, health, ct);
        }

        if (check.IsFailure)
        {
            return Result.Failure<Guid>(check.Error);
        }

        FamilyMember member = await FamilyMemberWriter.AddAsync(
            db, command.FamilyId, command.Member, false, health, OrganizationCalendar.Today(timeProvider), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success(member.Id);
    }
}

internal sealed class UpdateFamilyMemberValidator : AbstractValidator<UpdateFamilyMemberCommand>
{
    public UpdateFamilyMemberValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.MemberId).NotEmpty();
        FamilyMemberInputs.Rules(this, c => c.Member, genderRequired: false);
    }
}

/// <summary>Inventory.Beneficiaries.Update. The head's relation stays «رب الأسرة»; a non-head can't be made head here
/// (400). A null <c>Gender</c> keeps the stored value (a migrated member may have none). FR-BEN-005's date-of-birth
/// rule is <see cref="FamilyMember.UpdateDetails"/>'s.</summary>
internal sealed class UpdateFamilyMemberHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdateFamilyMemberCommand>
{
    public async Task<Result> HandleAsync(UpdateFamilyMemberCommand command, CancellationToken ct = default)
    {
        FamilyMember? member = await db.FamilyMembers.FirstOrDefaultAsync(m => m.Id == command.MemberId && m.FamilyId == command.FamilyId, ct);
        if (member is null)
        {
            return Result.Failure(FamilyMemberErrors.NotFound);
        }

        FamilyMemberInputs.TryRelation(command.Member.Relation, out FamilyRelation relation);
        if (!member.IsHead && relation == FamilyRelation.Head)
        {
            return Result.Failure(FamilyMemberErrors.RelationHeadNotAllowed);
        }

        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        string? nationalId = EgyptianNationalId.Normalize(command.Member.NationalId);
        Result check = nationalId == member.NationalId ? Result.Success() : await FamilyMemberWriter.CheckNationalIdAsync(db, nationalId, member.Id, ct);
        if (check.IsSuccess)
        {
            check = await FamilyMemberWriter.CheckLookupsAsync(db, command.Member, member, health, ct);
        }

        if (check.IsFailure)
        {
            return check;
        }

        FamilyMemberInput m = command.Member;
        member.UpdateDetails(
            m.FullNameAr, relation, m.RelationOther, FamilyMemberWriter.ParseGender(m.Gender) ?? member.Gender, m.NationalId, m.DateOfBirth,
            m.Phone, m.IsOrphan, m.EducationStatusId, m.EducationDetail, m.WorkStatusId, m.Occupation, m.Notes,
            OrganizationCalendar.Today(timeProvider));
        if (health)
        {
            member.SetHealth(m.HealthStatusId, m.HasDisability ?? false, m.HealthNotes);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ChangeFamilyMemberStatusValidator : AbstractValidator<ChangeFamilyMemberStatusCommand>
{
    public ChangeFamilyMemberStatusValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.MemberId).NotEmpty();
        RuleFor(c => c.Status).Must(s => EnumInput.TryParseDefined(s, out MemberStatus _)).WithMessage("الحالة: Active أو Deceased أو Left.");
        RuleFor(c => c.Reason).NotEmpty().WithMessage("السبب مطلوب.")
            .Length(FamilyEvent.ReasonTextMin, FamilyEvent.ReasonTextMax).WithMessage("السبب من 3 إلى 500 حرف.");
        RuleFor(c => c.ReasonKind).Must(k => k is null || EnumInput.TryParseDefined(k, out FamilyReasonKind _)).WithMessage("نوع السبب غير صالح.");
    }
}

/// <summary>Inventory.Beneficiaries.Update (plan §4.2): Active, Deceased or Left with a date (default today) and a reason.
/// A head can't leave or die here - 409 <c>FamilyMember.HeadMustBeReplaced</c> (the head change comes first). Writes a
/// <c>MemberStatusChanged</c> event on the family's history. FAM-A5: Deceased or Left while a live sponsorship names the
/// member is 409 <c>FamilyMember.HasLiveSponsorship</c> (F1); back to Active on a merged family is 409
/// <c>Family.AlreadyMerged</c> (F2 - its remaining members are history; their details stay editable).</summary>
internal sealed class ChangeFamilyMemberStatusHandler(
    BeneficiariesDbContext db, IEnumerable<IFamilyMemberUsageProbe> probes, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ChangeFamilyMemberStatusCommand>
{
    public async Task<Result> HandleAsync(ChangeFamilyMemberStatusCommand command, CancellationToken ct = default)
    {
        FamilyMember? member = await db.FamilyMembers.FirstOrDefaultAsync(m => m.Id == command.MemberId && m.FamilyId == command.FamilyId, ct);
        if (member is null)
        {
            return Result.Failure(FamilyMemberErrors.NotFound);
        }

        EnumInput.TryParseDefined(command.Status, out MemberStatus status);
        if (member.IsHead && status != MemberStatus.Active)
        {
            return Result.Failure(FamilyMemberErrors.HeadMustBeReplaced);
        }

        if (status == MemberStatus.Active
            && await db.Beneficiaries.AnyAsync(b => b.Id == member.FamilyId && b.MergedIntoId != null, ct))
        {
            return Result.Failure(FamilyErrors.AlreadyMerged);
        }

        if (status != MemberStatus.Active)
        {
            Result live = await FamilyMemberWriter.CheckNoLiveUsageAsync(db, probes, member.Id, ct);
            if (live.IsFailure)
            {
                return live;
            }
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        MemberStatus from = member.Status;
        member.ChangeStatus(status, command.Date ?? today, command.Reason);
        FamilyReasonKind reasonKind = EnumInput.TryParseDefined(command.ReasonKind, out FamilyReasonKind k)
            ? k
            : status == MemberStatus.Deceased ? FamilyReasonKind.Death : FamilyReasonKind.Other;
        db.FamilyEvents.Add(FamilyEvent.Record(
            command.FamilyId, FamilyEventKind.MemberStatusChanged, reasonKind, command.Reason,
            System.Text.Json.JsonSerializer.Serialize(new
            {
                memberId = member.Id,
                memberNumber = member.MemberNumber,
                fullNameAr = member.FullNameAr,
                from = from.ToString(),
                to = status.ToString(),
                date = command.Date ?? today,
            }),
            Guid.TryParse(currentUser.UserId, out Guid actor) ? actor : null, timeProvider.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class DeleteFamilyMemberValidator : AbstractValidator<DeleteFamilyMemberCommand>
{
    public DeleteFamilyMemberValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.MemberId).NotEmpty();
    }
}

/// <summary>
/// Inventory.Beneficiaries.Delete (FAM-A5/F3 - Admin only, the BS-A4 family delete's gate; was Update). <b>A recorded BR-007 exception</b> (FAM-A3): a member entered
/// by mistake is deleted - only a non-head (409 <c>FamilyMember.HeadCannotBeDeleted</c>) that nothing names (every
/// <see cref="IFamilyMemberUsageProbe"/> zero; 409 <c>FamilyMember.InUse</c> otherwise - record a status instead). The order
/// is the BS-A4 delete's: the EXCLUSIVE <see cref="FamilyMemberLinkLock"/> first (a sponsorship naming the member holds
/// it shared while it checks), then the probes, then the audit snapshot and the tracked delete. The family's events that
/// mention the member stay (history).
/// </summary>
internal sealed class DeleteFamilyMemberHandler(BeneficiariesDbContext db, IEnumerable<IFamilyMemberUsageProbe> probes)
    : ICommandHandler<DeleteFamilyMemberCommand>
{
    public async Task<Result> HandleAsync(DeleteFamilyMemberCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [FamilyMemberLinkLock.KeyFor(command.MemberId)], ct);
        FamilyMember? member = await db.FamilyMembers.FirstOrDefaultAsync(m => m.Id == command.MemberId && m.FamilyId == command.FamilyId, ct);
        if (member is null)
        {
            return Result.Failure(FamilyMemberErrors.NotFound);
        }

        if (member.IsHead)
        {
            return Result.Failure(FamilyMemberErrors.HeadCannotBeDeleted);
        }

        List<BeneficiaryUsage> usages = [];
        foreach (IFamilyMemberUsageProbe probe in probes)
        {
            usages.AddRange(await probe.CountAsync(command.MemberId, ct));
        }

        List<BeneficiaryUsage> used = [.. usages.Where(u => u.Count > 0)];
        if (used.Count > 0)
        {
            string usageAr = string.Join("، ", used.Select(u => u.Cancelled > 0 ? $"{u.KindAr}: {u.Count} (منها {u.Cancelled} ملغاة)" : $"{u.KindAr}: {u.Count}"));
            return Result.Failure(FamilyMemberErrors.InUse(
                usageAr, [.. used.Select(u => (object)new { moduleAr = u.ModuleAr, kindAr = u.KindAr, count = u.Count, cancelled = u.Cancelled })]));
        }

        string familyNumber = await db.Beneficiaries.Where(b => b.Id == member.FamilyId).Select(b => b.BeneficiaryNumber).FirstAsync(ct);
        AuditSnapshots.AttachToDelete(member, new
        {
            familyNumber,
            memberNumber = member.MemberNumber,
            fullNameAr = member.FullNameAr,
            relationAr = member.RelationAr,
            nationalId = member.NationalId,
            dateOfBirth = member.DateOfBirth,
            status = member.Status.ToString(),
            usages = usages.Select(u => new { moduleAr = u.ModuleAr, kindAr = u.KindAr, count = u.Count, cancelled = u.Cancelled }).ToList(),
        });
        db.FamilyMembers.Remove(member);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
