using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>
/// FC A1 (FAMILY-FINAL-ERD v4 §3.1): ONE PERSON of a family - table <c>ben."Beneficiaries"</c> (renamed from FAM's
/// <c>ben."FamilyMembers"</c> in <c>FamilyRenameV1</c>; same rows and ids). Identity, social status (personal - decision
/// S1), education, work, health and the person's own waiting flag live here; the household data stays on <see cref="Family"/>.
/// <para>
/// <see cref="BeneficiaryNumber"/> (<c>BEN_FAM_000001</c>, the global <c>ben_fam_number_seq</c>) stays with the person
/// across moves. Identity (ERD rule 3): <see cref="IdType"/> + a REQUIRED number, unique per (<see cref="IdType"/>,
/// <see cref="NationalId"/>) across every person whatever their status (<c>UX_Beneficiaries_IdNumber</c>). For an
/// Egyptian national id the date of birth and gender are DERIVED and read-only (<see cref="IdentityRules"/>); for a
/// passport or refugee card they are typed. Rows created before A1 may be incomplete: still readable, completed on their
/// next edit (<see cref="IsIdentityComplete"/>).
/// </para>
/// </summary>
internal sealed class Beneficiary : Entity, IAuditable
{
    public const string NumberSequence = "ben_fam_number_seq";
    public const string NumberPrefix = "BEN_FAM";
    public const int NumberWidth = 6;

    private Beneficiary()
    {
    }

    public const int WaitingReasonMax = 300;
    public const int NicknameMax = 100;

    public Guid FamilyId { get; private set; }
    public string BeneficiaryNumber { get; private set; } = null!;
    public string FullNameAr { get; private set; } = null!;
    public string? Nickname { get; private set; }
    public IdType IdType { get; private set; } = IdType.NationalId;
    public Guid? SocialStatusId { get; private set; }
    public bool IsWaiting { get; private set; }
    public DateOnly? WaitingSince { get; private set; }
    public string? WaitingReason { get; private set; }
    public FamilyRelation Relation { get; private set; }
    public string? RelationOther { get; private set; }
    public bool IsHead { get; private set; }
    public Gender? Gender { get; private set; }
    public string? NationalId { get; private set; }
    public DateOnly? DateOfBirth { get; private set; }
    public string? Phone { get; private set; }
    public bool IsOrphan { get; private set; }
    public Guid? EducationStatusId { get; private set; }
    public string? EducationDetail { get; private set; }
    public Guid? WorkStatusId { get; private set; }
    public string? Occupation { get; private set; }

    /// <summary>Health data is sensitive (plan §6): read and written only with <c>Inventory.Families.Members.Health</c>.</summary>
    public Guid? HealthStatusId { get; private set; }

    public bool HasDisability { get; private set; }
    public string? HealthNotes { get; private set; }
    public BeneficiaryStatus Status { get; private set; }
    public DateOnly? StatusDate { get; private set; }
    public string? StatusReason { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>FC-FIX-2 (R-M2, schema v5 §1): the day the person was registered (backfilled from the family's own date).
    /// Unchanged by a move.</summary>
    public DateOnly RegisteredOn { get; private set; }

    /// <summary>True when the stored identity satisfies ERD rule 3 (rows created before A1 may not).</summary>
    public bool IsIdentityComplete(DateOnly today) => IdentityRules.IsComplete(IdType, NationalId, DateOfBirth, Gender, today);

    /// <summary><paramref name="identity"/> is already validated (<see cref="IdentityRules.Resolve"/>). A head is created
    /// with <see cref="FamilyRelation.Head"/> whatever was sent.</summary>
    public static Result<Beneficiary> Create(
        Guid familyId, string beneficiaryNumber, string fullNameAr, string? nickname, FamilyRelation relation,
        string? relationOther, bool isHead, ResolvedIdentity identity, Guid? socialStatusId, string? phone, bool isOrphan,
        string? notes, DateOnly registeredOn)
    {
        if (familyId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(beneficiaryNumber))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(fullNameAr))
        {
            return DomainErrors.NameRequired;
        }

        var person = new Beneficiary
        {
            FamilyId = familyId,
            BeneficiaryNumber = beneficiaryNumber,
            FullNameAr = fullNameAr,
            Nickname = nickname,
            IsHead = isHead,
            SocialStatusId = socialStatusId,
            Phone = phone,
            IsOrphan = isOrphan,
            Notes = notes,
            Status = BeneficiaryStatus.Active,
            RegisteredOn = registeredOn,
        };
        person.ApplyIdentity(identity);
        person.SetRelationCore(isHead ? FamilyRelation.Head : relation, isHead ? null : relationOther);
        return person;
    }

    /// <summary>The personal fields. The relation is changed here only for a non-head; the head's relation changes only
    /// through the head change.</summary>
    public Result UpdateDetails(
        string fullNameAr, string? nickname, FamilyRelation relation, string? relationOther, ResolvedIdentity identity,
        Guid? socialStatusId, string? phone, bool isOrphan, Guid? educationStatusId, string? educationDetail,
        Guid? workStatusId, string? occupation, string? notes)
    {
        if (DomainErrors.Blank(fullNameAr))
        {
            return DomainErrors.NameRequired;
        }
        FullNameAr = fullNameAr;
        Nickname = nickname;
        ApplyIdentity(identity);
        SocialStatusId = socialStatusId;
        Phone = phone;
        IsOrphan = isOrphan;
        EducationStatusId = educationStatusId;
        EducationDetail = educationDetail;
        WorkStatusId = workStatusId;
        Occupation = occupation;
        Notes = notes;
<<<<<<< Updated upstream
        if (!IsHead)
=======
        IncomeStatusId = incomeStatusId;
        MonthlyIncome = monthlyIncome;
        IncomeSources = incomeSources;
    }

    public void Rename(string fullNameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullNameAr);
        FullNameAr = fullNameAr;
    }

    public void MarkMergedInto(Guid intoFamilyId)
    {
        if (intoFamilyId == Guid.Empty || intoFamilyId == Id)
>>>>>>> Stashed changes
        {
            SetRelationCore(relation, relationOther);
        }

        return Result.Success();
    }

    /// <summary>FC A1 (ERD rule 12, R7): the person's own waiting flag - set or cleared only on a user's request (W3);
    /// only an Active person can wait (<c>CK_Beneficiaries_Waiting</c>).</summary>
    public Result SetWaiting(bool isWaiting, DateOnly since, string? reason)
    {
        if (isWaiting && Status != BeneficiaryStatus.Active)
        {
            return BeneficiaryErrors.NotActiveForWaiting;
        }

        IsWaiting = isWaiting;
        WaitingSince = isWaiting ? since : null;
        WaitingReason = isWaiting ? reason : null;
        return Result.Success();
    }

    private void ApplyIdentity(ResolvedIdentity identity)
    {
        IdType = identity.IdType;
        NationalId = identity.Number;
        DateOfBirth = identity.DateOfBirth;
        Gender = identity.Gender;
    }

    /// <summary>FC A1 (S1): the personal social status (the alias family PUT applies the old family field to the head).</summary>
    public void SetSocialStatus(Guid? socialStatusId) => SocialStatusId = socialStatusId;

    public void SetEducationAndWork(Guid? educationStatusId, string? educationDetail, Guid? workStatusId, string? occupation)
    {
        EducationStatusId = educationStatusId;
        EducationDetail = educationDetail;
        WorkStatusId = workStatusId;
        Occupation = occupation;
    }

    /// <summary>Only a caller holding the health permission reaches this (plan §6: ignored on write otherwise).</summary>
    public void SetHealth(Guid? healthStatusId, bool hasDisability, string? healthNotes)
    {
        HealthStatusId = healthStatusId;
        HasDisability = hasDisability;
        HealthNotes = healthNotes;
    }

    /// <summary>Plan §4.2: a head cannot leave or die through this - the head is replaced first (the caller returns
    /// <c>Beneficiary.HeadMustBeReplaced</c>). Back to Active clears the date and reason.</summary>
    public Result ChangeStatus(BeneficiaryStatus status, DateOnly? date, string? reason)
    {
        if (IsHead && status != BeneficiaryStatus.Active)
        {
            return BeneficiaryErrors.HeadMustBeReplaced;
        }

        Status = status;
        StatusDate = status == BeneficiaryStatus.Active ? null : date;
        StatusReason = status == BeneficiaryStatus.Active ? null : reason;
        if (status != BeneficiaryStatus.Active)
        {
            // ERD rule 15: a person who died or left is no longer waiting.
            IsWaiting = false;
            WaitingSince = null;
            WaitingReason = null;
        }

        return Result.Success();
    }

    /// <summary>A4 (plan §4.3): this member becomes the head - Active only.</summary>
    public Result MakeHead()
    {
        if (Status != BeneficiaryStatus.Active)
        {
            return FamilyErrors.NewHeadInvalid;
        }

        IsHead = true;
        SetRelationCore(FamilyRelation.Head, null);
        return Result.Success();
    }

    /// <summary>A4: the old head steps down - an ordinary member with a new relation to the new head, or Deceased / Left.</summary>
    public Result StepDown(FamilyRelation relation, string? relationOther, BeneficiaryStatus status, DateOnly? date, string? reason)
    {
        IsHead = false;
        SetRelationCore(relation == FamilyRelation.Head ? FamilyRelation.Other : relation, relationOther);
        return ChangeStatus(status, date, reason);
    }

    /// <summary>A4: the relation to a (new) head - never Head itself (use <see cref="MakeHead"/>).</summary>
    public void SetRelation(FamilyRelation relation, string? relationOther)
    {
        if (IsHead)
        {
            return;
        }

        SetRelationCore(relation == FamilyRelation.Head ? FamilyRelation.Other : relation, relationOther);
    }

    /// <summary>A4 (plan §4.4/§4.5): the member joins another family, keeping its number. It arrives as an ordinary member
    /// unless the caller makes it the target's head afterwards.</summary>
    public Result MoveTo(Guid familyId, FamilyRelation relation, string? relationOther)
    {
        if (familyId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        FamilyId = familyId;
        IsHead = false;
        SetRelationCore(relation == FamilyRelation.Head ? FamilyRelation.Other : relation, relationOther);
        return Result.Success();
    }

    public string RelationAr => FamilyLabels.RelationAr(Relation, RelationOther);

    private void SetRelationCore(FamilyRelation relation, string? relationOther)
    {
        Relation = relation;
        RelationOther = relation == FamilyRelation.Other ? relationOther : null;
    }
}
