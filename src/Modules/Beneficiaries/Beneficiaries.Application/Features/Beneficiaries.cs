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
/// every member of every family, whatever their status. A clash is 409 <c>Beneficiary.NationalIdTaken</c> naming the
/// person, their relation and their family. The check-then-insert is serialised per id by an advisory lock
/// (<see cref="NationalIdLock"/>), so two concurrent registrations of one id can't both pass; the unique index
/// <c>UX_Beneficiaries_NationalId</c> stays the backstop. A malformed id is still only a warning (FR-BEN-005).</item>
/// <item><b>Lookups:</b> education, work and health statuses exist (400) and a newly given one is active (409); one a member
/// already holds may stay (the BS-A2 rule).</item>
/// <item><b>Health (plan §6):</b> the health fields are applied only when the caller holds
/// <c>Inventory.Families.Members.Health</c> - otherwise they are ignored and the stored values stay.</item>
/// </list>
/// </summary>
internal static class BeneficiaryInputs
{
    public const int MaxMembersPerRequest = 30;

    public static void Rules<T>(AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, BeneficiaryInput>> member, bool genderRequired)
        where T : class =>
        // A null child is skipped by SetValidator; NotNull reports it.
        v.RuleFor(member).NotNull().WithMessage("بيانات الفرد مطلوبة.")
            .SetValidator(genderRequired ? new NewBeneficiaryInputValidator() : new EditedBeneficiaryInputValidator());

    public static bool TryRelation(string? value, out FamilyRelation relation) => EnumInput.TryParseDefined(value, out relation);
}

/// <summary>The member rules. Two parameterless subclasses, because the module's validator scan registers every concrete
/// validator in DI: a new member needs a gender; an edit may leave it empty (a migrated member can have none).</summary>
internal abstract class BeneficiaryInputValidator : AbstractValidator<BeneficiaryInput>
{
    protected BeneficiaryInputValidator(bool genderRequired)
    {
        RuleFor(m => m.FullNameAr).NotEmpty().WithMessage("اسم الفرد مطلوب.").MaximumLength(150);
        RuleFor(m => m.Relation).Must(r => BeneficiaryInputs.TryRelation(r, out _)).WithMessage("صلة القرابة غير صالحة.");
        RuleFor(m => m.RelationOther).NotEmpty().WithMessage("اكتب صلة القرابة عند اختيار «أخرى».")
            .When(m => BeneficiaryInputs.TryRelation(m.Relation, out FamilyRelation r) && r == FamilyRelation.Other);
        RuleFor(m => m.RelationOther).MaximumLength(60);
        _ = genderRequired; // FC A1: the gender is derived (national id) or checked by IdentityRules (passport, refugee card)
        RuleFor(m => m.IdType).Must(t => t is null || EnumInput.TryParseDefined(t, out IdType _))
            .WithMessage("نوع الهوية: NationalId أو Passport أو RefugeeCard.");
        RuleFor(m => m.Nickname).MaximumLength(Beneficiary.NicknameMax);
        RuleFor(m => m.Gender).Must(g => g is null || EnumInput.TryParseDefined(g, out Gender _)).WithMessage("النوع غير صالح.");
        RuleFor(m => m.NationalId).MaximumLength(30);
        RuleFor(m => m.Phone).MaximumLength(30);
        RuleFor(m => m.EducationDetail).MaximumLength(100);
        RuleFor(m => m.Occupation).MaximumLength(100);
        RuleFor(m => m.HealthNotes).MaximumLength(500);
        RuleFor(m => m.Notes).MaximumLength(1000);
    }
}

internal sealed class NewBeneficiaryInputValidator() : BeneficiaryInputValidator(genderRequired: true);

internal sealed class EditedBeneficiaryInputValidator() : BeneficiaryInputValidator(genderRequired: false);

/// <summary>FAM-A2: serialises the national-id check-then-insert per normalised id (an FNV-1a hash under tag 0x464E "FN" -
/// the <c>FamilyLinkLock</c> key shape). Taken before the check, in the command's transaction.</summary>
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

internal static class BeneficiaryWriter
{
    /// <summary>FC A1 (ERD rule 3): the identity to store, or the 400 that names what is wrong.</summary>
    public static Result<ResolvedIdentity> ResolveIdentity(BeneficiaryInput input, DateOnly today)
    {
        IdType idType = EnumInput.TryParseDefined(input.IdType, out IdType t) ? t : IdType.NationalId;
        (ResolvedIdentity? identity, IdentityError? error) = IdentityRules.Resolve(idType, input.NationalId, input.DateOfBirth, ParseGender(input.Gender), today);
        return error switch
        {
            null => Result.Success(identity!.Value),
            { Kind: IdentityErrorKind.NumberRequired } => Result.Failure<ResolvedIdentity>(BeneficiaryErrors.IdNumberRequired),
            { Kind: IdentityErrorKind.NationalIdInvalid } => Result.Failure<ResolvedIdentity>(BeneficiaryErrors.NationalIdInvalid(IdentityRules.ProblemAr(error.Problem))),
            _ => Result.Failure<ResolvedIdentity>(BeneficiaryErrors.IdentityFieldsRequired),
        };
    }

    /// <summary>Plan §3.1 / FC A1: 409 when any OTHER person (any family, any status) holds the same (ID type, number).</summary>
    public static async Task<Result> CheckIdNumberAsync(BeneficiariesDbContext db, ResolvedIdentity identity, Guid? exceptMemberId, CancellationToken ct)
    {
        string nationalId = identity.Number;
        IdType idType = identity.IdType;
        await AdvisoryLock.AcquireXactAsync(db, [NationalIdLock.KeyFor(nationalId)], ct);
        var holder = await db.Beneficiaries.AsNoTracking()
            .Where(m => m.IdType == idType && m.NationalId == nationalId && (exceptMemberId == null || m.Id != exceptMemberId))
            .Join(db.Families, m => m.FamilyId, b => b.Id, (m, b) => new
            {
                m.BeneficiaryNumber,
                m.FullNameAr,
                m.Relation,
                m.RelationOther,
                b.Id,
                b.FamilyNumber,
                FamilyName = b.NameAr,
            })
            .FirstOrDefaultAsync(ct);
        if (holder is null)
        {
            return Result.Success();
        }

        string headName = await db.Beneficiaries.AsNoTracking()
            .Where(m => m.FamilyId == holder.Id && m.IsHead && m.Status == BeneficiaryStatus.Active)
            .Select(m => m.FullNameAr)
            .FirstOrDefaultAsync(ct) ?? "—";
        return Result.Failure(BeneficiaryErrors.NationalIdTaken(
            holder.BeneficiaryNumber, holder.FullNameAr, FamilyLabels.RelationAr(holder.Relation, holder.RelationOther),
            holder.FamilyNumber, holder.FamilyName, headName));
    }

    /// <summary>Education, work and (when <paramref name="health"/>) health statuses: exist (400), and a newly given one is
    /// active (409) - an unchanged one may stay inactive.</summary>
    public static async Task<Result> CheckLookupsAsync(
        BeneficiariesDbContext db, BeneficiaryInput input, Beneficiary? current, bool health, CancellationToken ct)
    {
        if (input.SocialStatusId is Guid ss)
        {
            bool? active = await db.SocialStatuses.Where(x => x.Id == ss).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
            if (active is null)
            {
                return Result.Failure(BeneficiaryErrors.SocialStatusNotFound);
            }

            if (active == false && ss != current?.SocialStatusId)
            {
                return Result.Failure(BeneficiaryErrors.LookupInactive);
            }
        }

        if (input.EducationStatusId is Guid e)
        {
            bool? active = await db.EducationStatuses.Where(x => x.Id == e).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
            if (active is null)
            {
                return Result.Failure(BeneficiaryErrors.EducationStatusNotFound);
            }

            if (active == false && e != current?.EducationStatusId)
            {
                return Result.Failure(BeneficiaryErrors.LookupInactive);
            }
        }

        if (input.WorkStatusId is Guid w)
        {
            bool? active = await db.WorkStatuses.Where(x => x.Id == w).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
            if (active is null)
            {
                return Result.Failure(BeneficiaryErrors.WorkStatusNotFound);
            }

            if (active == false && w != current?.WorkStatusId)
            {
                return Result.Failure(BeneficiaryErrors.LookupInactive);
            }
        }

        if (health && input.HealthStatusId is Guid h)
        {
            bool? active = await db.HealthStatuses.Where(x => x.Id == h).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
            if (active is null)
            {
                return Result.Failure(BeneficiaryErrors.HealthStatusNotFound);
            }

            if (active == false && h != current?.HealthStatusId)
            {
                return Result.Failure(BeneficiaryErrors.LookupInactive);
            }
        }

        return Result.Success();
    }

    /// <summary>A new member of <paramref name="familyId"/>, numbered from <c>ben_fam_number_seq</c>. The caller has checked
    /// the input (national id, lookups). A head is always «رب الأسرة».</summary>
    public static async Task<Result<Beneficiary>> AddAsync(
        BeneficiariesDbContext db, Guid familyId, BeneficiaryInput input, ResolvedIdentity identity, bool isHead, bool health, DateOnly today, CancellationToken ct)
    {
        string number = await DocumentNumbering.NextAsync(db, Beneficiary.NumberSequence, Beneficiary.NumberPrefix, Beneficiary.NumberWidth, ct);
        BeneficiaryInputs.TryRelation(input.Relation, out FamilyRelation relation);
        Result<Beneficiary> memberResult = Beneficiary.Create(
            familyId, number, input.FullNameAr, input.Nickname, relation, input.RelationOther, isHead, identity, input.SocialStatusId,
            input.Phone, input.IsOrphan, input.Notes, today);
        if (memberResult.IsFailure)
        {
            return memberResult.Error;
        }

        Beneficiary member = memberResult.Value!;
        member.SetEducationAndWork(input.EducationStatusId, input.EducationDetail, input.WorkStatusId, input.Occupation);
        if (health)
        {
            member.SetHealth(input.HealthStatusId, input.HasDisability ?? false, input.HealthNotes);
        }

        db.Beneficiaries.Add(member);
        return member;
    }

    public static Gender? ParseGender(string? value) => EnumInput.TryParseDefined(value, out Gender g) ? g : null;

    /// <summary>FAM-A5 (F1): the one check before a member is recorded Deceased or Left (the member status change and the
    /// old head in a head change) - 409 <c>Beneficiary.HasLiveSponsorship</c> while any
    /// <see cref="IBeneficiaryUsageProbe.LiveAsync"/> returns a document. Takes the member's link key EXCLUSIVELY first (the
    /// member delete's order): a sponsorship being linked to the member holds it shared until it commits, so it either
    /// lands before this read or its <see cref="BeneficiaryLinkGuard"/> waits and then sees the new status.</summary>
    public static async Task<Result> CheckNoLiveUsageAsync(
        BeneficiariesDbContext db, IEnumerable<IBeneficiaryUsageProbe> probes, Guid memberId, CancellationToken ct)
    {
        await AdvisoryLock.AcquireXactAsync(db, [BeneficiaryLinkLock.KeyFor(memberId)], ct);
        List<LiveBeneficiaryUsage> live = [];
        foreach (IBeneficiaryUsageProbe probe in probes)
        {
            live.AddRange(await probe.LiveAsync(memberId, ct));
        }

        if (live.Count == 0)
        {
            return Result.Success();
        }

        string usageAr = string.Join("، ", live.Select(u => $"{u.KindAr}: {u.Numbers.Count} ({string.Join("، ", u.Numbers)})"));
        return Result.Failure(BeneficiaryErrors.HasLiveSponsorship(
            usageAr, [.. live.Select(u => (object)new { moduleAr = u.ModuleAr, kindAr = u.KindAr, count = u.Numbers.Count, numbers = u.Numbers })]));
    }
}

/// <summary>FAM-A2: the one member read shape (plan §6). Health fields only when <paramref name="health"/>.</summary>
internal static class BeneficiaryRead
{
    public static async Task<IReadOnlyList<BeneficiaryDto>> ForFamilyAsync(
        BeneficiariesDbContext db, Guid familyId, bool health, DateOnly today, CancellationToken ct)
    {
        List<Beneficiary> members = await db.Beneficiaries.AsNoTracking()
            .Where(m => m.FamilyId == familyId)
            .OrderBy(m => m.Status).ThenByDescending(m => m.IsHead).ThenByDescending(m => m.IsOrphan).ThenBy(m => m.BeneficiaryNumber)
            .ToListAsync(ct);
        Guid[] lookupIds = [.. members.SelectMany(m => new[] { m.EducationStatusId, m.WorkStatusId, m.HealthStatusId, m.SocialStatusId }).OfType<Guid>().Distinct()];
        var names = (await db.EducationStatuses.Where(x => lookupIds.Contains(x.Id)).Select(x => new { x.Id, x.NameAr })
                .Concat(db.SocialStatuses.Where(x => lookupIds.Contains(x.Id)).Select(x => new { x.Id, x.NameAr }))
                .Concat(db.WorkStatuses.Where(x => lookupIds.Contains(x.Id)).Select(x => new { x.Id, x.NameAr }))
                .Concat(db.HealthStatuses.Where(x => lookupIds.Contains(x.Id)).Select(x => new { x.Id, x.NameAr }))
                .ToListAsync(ct))
            .ToDictionary(x => x.Id, x => x.NameAr);
        LookupRef? Ref(Guid? id) => id is Guid g && names.TryGetValue(g, out string? n) ? new LookupRef(g, n) : null;

        return [.. members.Select(m => ToDto(m, Ref, health, today))];
    }

    /// <summary>The one person read shape - the list and the by-id read share it.</summary>
    public static BeneficiaryDto ToDto(Beneficiary m, Func<Guid?, LookupRef?> lookup, bool health, DateOnly today) =>
        new(
            m.Id, m.FamilyId, m.BeneficiaryNumber, m.FullNameAr, m.Nickname, m.Relation.ToString(), m.RelationAr, m.RelationOther,
            m.IsHead, m.IdType.ToString(), FamilyLabels.IdTypeAr(m.IdType), m.NationalId, m.IsIdentityComplete(today),
            m.Gender?.ToString(), m.DateOfBirth, IdentityRules.AgeYears(m.DateOfBirth, today), lookup(m.SocialStatusId), m.Phone,
            m.IsOrphan, lookup(m.EducationStatusId), m.EducationDetail, lookup(m.WorkStatusId), m.Occupation,
            health ? lookup(m.HealthStatusId) : null, health ? m.HasDisability : null, health ? m.HealthNotes : null,
            m.Status.ToString(), FamilyLabels.StatusAr(m.Status), m.StatusDate, m.StatusReason,
            m.IsWaiting, m.WaitingSince, m.WaitingReason, m.Notes, m.RegisteredOn);

    /// <summary>One person (any status).</summary>
    public static async Task<BeneficiaryDto?> OneAsync(BeneficiariesDbContext db, Guid familyId, Guid id, bool health, DateOnly today, CancellationToken ct)
    {
        Beneficiary? m = await db.Beneficiaries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.FamilyId == familyId, ct);
        if (m is null)
        {
            return null;
        }

        Guid[] ids = [.. new[] { m.EducationStatusId, m.WorkStatusId, m.HealthStatusId, m.SocialStatusId }.OfType<Guid>()];
        var names = (await db.EducationStatuses.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.NameAr })
                .Concat(db.SocialStatuses.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.NameAr }))
                .Concat(db.WorkStatuses.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.NameAr }))
                .Concat(db.HealthStatuses.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.NameAr }))
                .ToListAsync(ct))
            .ToDictionary(x => x.Id, x => x.NameAr);
        return ToDto(m, g => g is Guid k && names.TryGetValue(k, out string? n) ? new LookupRef(k, n) : null, health, today);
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

internal sealed class GetBeneficiariesHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetBeneficiariesQuery, IReadOnlyList<BeneficiaryDto>>
{
    public async Task<Result<IReadOnlyList<BeneficiaryDto>>> HandleAsync(GetBeneficiariesQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AnyAsync(b => b.Id == query.FamilyId, ct))
        {
            return Result.Failure<IReadOnlyList<BeneficiaryDto>>(FamilyErrors.NotFound);
        }

        bool health = currentUser.HasHealth();
        return Result.Success(await BeneficiaryRead.ForFamilyAsync(db, query.FamilyId, health, OrganizationCalendar.Today(timeProvider), ct));
    }
}

internal sealed class AddBeneficiaryValidator : AbstractValidator<AddBeneficiaryCommand>
{
    public AddBeneficiaryValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        BeneficiaryInputs.Rules(this, c => c.Member, genderRequired: true);
    }
}

/// <summary>Inventory.Families.Update - a new non-head member (a second head is never added here: 400
/// <c>Beneficiary.RelationHeadNotAllowed</c>). FAM-A5 (F2): never to a merged family (409 <c>Family.AlreadyMerged</c>).</summary>
internal sealed class AddBeneficiaryHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<AddBeneficiaryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddBeneficiaryCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct); // RVF: the family key first - every writer takes it before the row
        var family = await db.Families.Where(b => b.Id == command.FamilyId).Select(b => new { b.MergedIntoId }).FirstOrDefaultAsync(ct);
        if (family is null)
        {
            return Result.Failure<Guid>(FamilyErrors.NotFound);
        }

        // FAM-A5 (F2): a merged family is inactive for good - a member added to it would be stranded.
        if (family.MergedIntoId is not null)
        {
            return Result.Failure<Guid>(FamilyErrors.AlreadyMerged);
        }

        BeneficiaryInputs.TryRelation(command.Member.Relation, out FamilyRelation relation);
        if (relation == FamilyRelation.Head)
        {
            return Result.Failure<Guid>(BeneficiaryErrors.RelationHeadNotAllowed);
        }

        bool health = currentUser.HasHealth();
        Result<ResolvedIdentity> identity = BeneficiaryWriter.ResolveIdentity(command.Member, OrganizationCalendar.Today(timeProvider));
        if (identity.IsFailure)
        {
            return Result.Failure<Guid>(identity.Error);
        }

        Result check = await BeneficiaryWriter.CheckIdNumberAsync(db, identity.Value, null, ct);
        if (check.IsSuccess)
        {
            check = await BeneficiaryWriter.CheckLookupsAsync(db, command.Member, null, health, ct);
        }

        if (check.IsFailure)
        {
            return Result.Failure<Guid>(check.Error);
        }

        Result<Beneficiary> member = await BeneficiaryWriter.AddAsync(db, command.FamilyId, command.Member, identity.Value, false, health, OrganizationCalendar.Today(timeProvider), ct);
        if (member.IsFailure)
        {
            return member.Error;
        }

        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, command.FamilyId, ct); // FC A2 (F8): the active-members count
        return Result.Success(member.Value!.Id);
    }
}

internal sealed class UpdateBeneficiaryValidator : AbstractValidator<UpdateBeneficiaryCommand>
{
    public UpdateBeneficiaryValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.BeneficiaryId).NotEmpty();
        BeneficiaryInputs.Rules(this, c => c.Member, genderRequired: false);
    }
}

/// <summary>Inventory.Families.Update. The head's relation stays «رب الأسرة»; a non-head can't be made head here
/// (400). A null <c>Gender</c> keeps the stored value (a migrated member may have none). FR-BEN-005's date-of-birth
/// rule is <see cref="Beneficiary.UpdateDetails"/>'s.</summary>
internal sealed class UpdateBeneficiaryHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdateBeneficiaryCommand>
{
    public async Task<Result> HandleAsync(UpdateBeneficiaryCommand command, CancellationToken ct = default)
    {
        // RVF: family key → national-id key, the order AddBeneficiary uses (two writers never wait on each other in reverse).
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        Beneficiary? member = await db.Beneficiaries.FirstOrDefaultAsync(m => m.Id == command.BeneficiaryId && m.FamilyId == command.FamilyId, ct);
        if (member is null)
        {
            return Result.Failure(BeneficiaryErrors.NotFound);
        }

        BeneficiaryInputs.TryRelation(command.Member.Relation, out FamilyRelation relation);
        if (!member.IsHead && relation == FamilyRelation.Head)
        {
            return Result.Failure(BeneficiaryErrors.RelationHeadNotAllowed);
        }

        bool health = currentUser.HasHealth();
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<ResolvedIdentity> identity = BeneficiaryWriter.ResolveIdentity(command.Member, today);
        if (identity.IsFailure)
        {
            // FC A1 (rule 3): a row from before the identity rule must be completed on its next edit.
            return member.IsIdentityComplete(today) ? Result.Failure(identity.Error) : Result.Failure(BeneficiaryErrors.IdentityIncomplete);
        }

        Result check = identity.Value.Number == member.NationalId && identity.Value.IdType == member.IdType
            ? Result.Success()
            : await BeneficiaryWriter.CheckIdNumberAsync(db, identity.Value, member.Id, ct);
        if (check.IsSuccess)
        {
            check = await BeneficiaryWriter.CheckLookupsAsync(db, command.Member, member, health, ct);
        }

        if (check.IsFailure)
        {
            return check;
        }

        BeneficiaryInput m = command.Member;
        Result updated = member.UpdateDetails(
            m.FullNameAr, m.Nickname, relation, m.RelationOther, identity.Value, m.SocialStatusId, m.Phone, m.IsOrphan,
            m.EducationStatusId, m.EducationDetail, m.WorkStatusId, m.Occupation, m.Notes);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        if (health)
        {
            member.SetHealth(m.HealthStatusId, m.HasDisability ?? false, m.HealthNotes);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetBeneficiaryHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetBeneficiaryQuery, BeneficiaryDto>
{
    public async Task<Result<BeneficiaryDto>> HandleAsync(GetBeneficiaryQuery query, CancellationToken ct = default)
    {
        BeneficiaryDto? dto = await BeneficiaryRead.OneAsync(
            db, query.FamilyId, query.BeneficiaryId, currentUser.HasHealth(),
            OrganizationCalendar.Today(timeProvider), ct);
        return dto is null ? Result.Failure<BeneficiaryDto>(BeneficiaryErrors.NotFound) : Result.Success(dto);
    }
}

internal sealed class SetBeneficiaryWaitingValidator : AbstractValidator<SetBeneficiaryWaitingCommand>
{
    public SetBeneficiaryWaitingValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.BeneficiaryId).NotEmpty();
        RuleFor(c => c.Reason).MaximumLength(Beneficiary.WaitingReasonMax);
    }
}

/// <summary>Inventory.Beneficiaries.Update (FC A1, ERD rule 12, R7): sets or clears the person's waiting flag. Only an
/// Active person waits (409 <c>Beneficiary.NotActiveForWaiting</c>); setting it needs a reason (400). Never automatic (W3).</summary>
internal sealed class SetBeneficiaryWaitingHandler(BeneficiariesDbContext db, TimeProvider timeProvider)
    : ICommandHandler<SetBeneficiaryWaitingCommand>
{
    public async Task<Result> HandleAsync(SetBeneficiaryWaitingCommand command, CancellationToken ct = default)
    {
        Beneficiary? member = await db.Beneficiaries.FirstOrDefaultAsync(m => m.Id == command.BeneficiaryId && m.FamilyId == command.FamilyId, ct);
        if (member is null)
        {
            return Result.Failure(BeneficiaryErrors.NotFound);
        }

        if (command.IsWaiting)
        {
            if (member.Status != BeneficiaryStatus.Active)
            {
                return Result.Failure(BeneficiaryErrors.NotActiveForWaiting);
            }

            if (ReasonRules.TooShort(command.Reason))
            {
                return Result.Failure(BeneficiaryErrors.WaitingReasonRequired);
            }
        }

        Result waiting = member.SetWaiting(command.IsWaiting, OrganizationCalendar.Today(timeProvider), command.Reason?.Trim());
        if (waiting.IsFailure)
        {
            return waiting.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ChangeBeneficiaryStatusValidator : AbstractValidator<ChangeBeneficiaryStatusCommand>
{
    public ChangeBeneficiaryStatusValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.BeneficiaryId).NotEmpty();
        RuleFor(c => c.Status).Must(s => EnumInput.TryParseDefined(s, out BeneficiaryStatus _)).WithMessage("الحالة: Active أو Deceased أو Left.");
        RuleFor(c => c.Reason).NotEmpty().WithMessage("السبب مطلوب.")
            .Length(FamilyEvent.ReasonTextMin, FamilyEvent.ReasonTextMax).WithMessage("السبب من 3 إلى 500 حرف.");
        RuleFor(c => c.ReasonKind).Must(k => k is null || EnumInput.TryParseDefined(k, out FamilyReasonKind _)).WithMessage("نوع السبب غير صالح.");
    }
}

/// <summary>Inventory.Families.Update (plan §4.2): Active, Deceased or Left with a date (default today) and a reason.
/// A head can't leave or die here - 409 <c>Beneficiary.HeadMustBeReplaced</c> (the head change comes first). Writes a
/// <c>MemberStatusChanged</c> event on the family's history. FAM-A5: Deceased or Left while a live sponsorship names the
/// member is 409 <c>Beneficiary.HasLiveSponsorship</c> (F1); back to Active on a merged family is 409
/// <c>Family.AlreadyMerged</c> (F2 - its remaining members are history; their details stay editable).</summary>
internal sealed class ChangeBeneficiaryStatusHandler(
    BeneficiariesDbContext db, IEnumerable<IBeneficiaryUsageProbe> probes, IEnumerable<IFamilyRestructureBlockerProbe> blockers,
    ICurrentUser currentUser, TimeProvider timeProvider, IEnumerable<Beneficiaries.Contracts.Needs.INeedUsageProbe> needProbes)
    : ICommandHandler<ChangeBeneficiaryStatusCommand, IReadOnlyList<string>>
{
    public async Task<Result<IReadOnlyList<string>>> HandleAsync(ChangeBeneficiaryStatusCommand command, CancellationToken ct = default)
    {
        Beneficiary? member = await db.Beneficiaries.FirstOrDefaultAsync(m => m.Id == command.BeneficiaryId && m.FamilyId == command.FamilyId, ct);
        if (member is null)
        {
            return Result.Failure<IReadOnlyList<string>>(BeneficiaryErrors.NotFound);
        }

        EnumInput.TryParseDefined(command.Status, out BeneficiaryStatus status);
        if (member.IsHead && status != BeneficiaryStatus.Active)
        {
            return Result.Failure<IReadOnlyList<string>>(BeneficiaryErrors.HeadMustBeReplaced);
        }

        if (status == BeneficiaryStatus.Active
            && await db.Families.AnyAsync(b => b.Id == member.FamilyId && b.MergedIntoId != null, ct))
        {
            return Result.Failure<IReadOnlyList<string>>(FamilyErrors.AlreadyMerged);
        }

        // FC A2 (F8): the family key before the person key (the recompute below takes it; family → person everywhere).
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(member.FamilyId)], ct);
        if (status != BeneficiaryStatus.Active)
        {
            Result live = await BeneficiaryWriter.CheckNoLiveUsageAsync(db, probes, member.Id, ct);
            if (live.IsFailure)
            {
                return live.Error;
            }
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        BeneficiaryStatus from = member.Status;
        Result changed = member.ChangeStatus(status, command.Date ?? today, command.Reason);
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        await Needs.NeedLifecycle.CancelDraftNeedsAsync(db, needProbes, member.Id, status, command.Date ?? today, ct); // ERD rule 15
        FamilyReasonKind reasonKind = EnumInput.TryParseDefined(command.ReasonKind, out FamilyReasonKind k)
            ? k
            : status == BeneficiaryStatus.Deceased ? FamilyReasonKind.Death : FamilyReasonKind.Other;
        Result<FamilyEvent> familyEvent1 = FamilyEvent.Record(
            command.FamilyId, FamilyEventKind.MemberStatusChanged, reasonKind, command.Reason,
            System.Text.Json.JsonSerializer.Serialize(new
            {
                memberId = member.Id,
                memberNumber = member.BeneficiaryNumber,
                fullNameAr = member.FullNameAr,
                from = from.ToString(),
                to = status.ToString(),
                date = command.Date ?? today,
            }),
            Guid.TryParse(currentUser.UserId, out Guid actor) ? actor : null, timeProvider.GetUtcNow().UtcDateTime).AddTo(db.FamilyEvents);
        if (familyEvent1.IsFailure)
        {
            return familyEvent1.Error;
        }

        // LR (owner review R1): a death or a departure is NEVER blocked by lent units - the response warns, and the family's
        // history gets a «الإعارة» row so staff collect the units from the family.
        IReadOnlyList<string> warnings = status is BeneficiaryStatus.Deceased or BeneficiaryStatus.Left
            ? await LendingWarnings.ForMemberAsync(db, blockers, member, status, currentUser, timeProvider, ct)
            : [];

        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, member.FamilyId, ct); // FC A2 (F8): the active-members count
        return Result.Success(warnings);
    }
}

/// <summary>
/// LR (owner review R1) + LR-FIX-1: the one place a person who dies or leaves while holding lent units is reported - the
/// person-status change and the head change both call it. Never blocks: returns the warning and writes a
/// <c>MemberDiedWithLending</c> row on the family's history.
/// </summary>
internal static class LendingWarnings
{
    public static async Task<IReadOnlyList<string>> ForMemberAsync(
        BeneficiariesDbContext db, IEnumerable<IFamilyRestructureBlockerProbe> blockers, Beneficiary member, BeneficiaryStatus status,
        ICurrentUser currentUser, TimeProvider timeProvider, CancellationToken ct)
    {
        int openUnits = 0;
        foreach (IFamilyRestructureBlockerProbe probe in blockers)
        {
            openUnits += (await probe.CountForMembersAsync(member.FamilyId, [member.Id], ct))
                .Where(b => b.Code == FamilyRestructureBlockerCodes.OpenLending).Sum(b => b.Count);
        }

        if (openUnits == 0)
        {
            return [];
        }

        string text = $"لدى {member.FullNameAr} عهدة معارة نشطة: {openUnits} جهاز - تُستلم من الأسرة.";
        FamilyEvent.Record(
            member.FamilyId, FamilyEventKind.MemberDiedWithLending, FamilyReasonKind.Other, text,
            System.Text.Json.JsonSerializer.Serialize(new { memberId = member.Id, memberNumber = member.BeneficiaryNumber, openUnits, to = status.ToString() }),
            Guid.TryParse(currentUser.UserId, out Guid by) ? by : null, timeProvider.GetUtcNow().UtcDateTime).AddTo(db.FamilyEvents);
        return [text];
    }
}

internal sealed class DeleteBeneficiaryValidator : AbstractValidator<DeleteBeneficiaryCommand>
{
    public DeleteBeneficiaryValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.BeneficiaryId).NotEmpty();
    }
}

/// <summary>
/// Inventory.Families.Delete (FAM-A5/F3 - Admin only, the BS-A4 family delete's gate; was Update). <b>A recorded BR-007 exception</b> (FAM-A3): a member entered
/// by mistake is deleted - only a non-head (409 <c>Beneficiary.HeadCannotBeDeleted</c>) that nothing names (every
/// <see cref="IBeneficiaryUsageProbe"/> zero; 409 <c>Beneficiary.InUse</c> otherwise - record a status instead). The order
/// is the BS-A4 delete's: the EXCLUSIVE <see cref="BeneficiaryLinkLock"/> first (a sponsorship naming the member holds
/// it shared while it checks), then the probes, then the audit snapshot and the tracked delete. The family's events that
/// mention the member stay (history).
/// </summary>
internal sealed class DeleteBeneficiaryHandler(BeneficiariesDbContext db, IEnumerable<IBeneficiaryUsageProbe> probes)
    : ICommandHandler<DeleteBeneficiaryCommand>
{
    public async Task<Result> HandleAsync(DeleteBeneficiaryCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct); // FC A2: family → person
        await AdvisoryLock.AcquireXactAsync(db, [BeneficiaryLinkLock.KeyFor(command.BeneficiaryId)], ct);
        Beneficiary? member = await db.Beneficiaries.FirstOrDefaultAsync(m => m.Id == command.BeneficiaryId && m.FamilyId == command.FamilyId, ct);
        if (member is null)
        {
            return Result.Failure(BeneficiaryErrors.NotFound);
        }

        if (member.IsHead)
        {
            return Result.Failure(BeneficiaryErrors.HeadCannotBeDeleted);
        }

        List<FamilyUsage> usages = [];
        foreach (IBeneficiaryUsageProbe probe in probes)
        {
            usages.AddRange(await probe.CountAsync(command.BeneficiaryId, ct));
        }

        // FC-FIX-2 (R-M4, ERD rule 16): the person's own case-study rows link them too - never a raw foreign-key error.
        int needs = await db.Needs.CountAsync(n => n.BeneficiaryId == command.BeneficiaryId, ct);
        int moneyLines = await db.FamilyIncomes.CountAsync(m => m.BeneficiaryId == command.BeneficiaryId, ct)
            + await db.FamilyExpenses.CountAsync(m => m.BeneficiaryId == command.BeneficiaryId, ct);
        int attachments = await db.Attachments.CountAsync(a => a.BeneficiaryId == command.BeneficiaryId, ct);
        if (needs > 0)
        {
            usages.Add(new FamilyUsage("المستفيدون", "احتياجات", needs));
        }

        if (moneyLines > 0)
        {
            usages.Add(new FamilyUsage("المستفيدون", "بنود دخل ومصروفات", moneyLines));
        }

        if (attachments > 0)
        {
            usages.Add(new FamilyUsage("المستفيدون", "مرفقات", attachments));
        }

        List<FamilyUsage> used = [.. usages.Where(u => u.Count > 0)];
        if (used.Count > 0)
        {
            string usageAr = string.Join("، ", used.Select(u => u.Cancelled > 0 ? $"{u.KindAr}: {u.Count} (منها {u.Cancelled} ملغاة)" : $"{u.KindAr}: {u.Count}"));
            return Result.Failure(BeneficiaryErrors.InUse(
                usageAr, [.. used.Select(u => (object)new { moduleAr = u.ModuleAr, kindAr = u.KindAr, count = u.Count, cancelled = u.Cancelled })]));
        }

        string familyNumber = await db.Families.Where(b => b.Id == member.FamilyId).Select(b => b.FamilyNumber).FirstAsync(ct);
        AuditSnapshots.AttachToDelete(member, new
        {
            familyNumber,
            memberNumber = member.BeneficiaryNumber,
            fullNameAr = member.FullNameAr,
            relationAr = member.RelationAr,
            nationalId = member.NationalId,
            dateOfBirth = member.DateOfBirth,
            status = member.Status.ToString(),
            usages = usages.Select(u => new { moduleAr = u.ModuleAr, kindAr = u.KindAr, count = u.Count, cancelled = u.Cancelled }).ToList(),
        });
        db.Beneficiaries.Remove(member);
        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, member.FamilyId, ct); // FC A2 (F8): the active-members count
        return Result.Success();
    }
}
