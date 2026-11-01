using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>
/// FAM-A1 (plan §2.2, O7): a named person in a family - identity, education, work and health live here; the general data
/// (address, phone, social status, case types, priority, income, attachments) stays on the family (<see cref="Beneficiary"/>,
/// same table and id as before).
/// <para>
/// <see cref="MemberNumber"/> (<c>BEN_FAM_000001</c>, the global <c>ben_fam_number_seq</c>) stays with the person across
/// moves - it never encodes the family. <see cref="NationalId"/> is stored normalised
/// (<see cref="EgyptianNationalId.Normalize"/>) and is unique across every member of every family, whatever their status
/// (<c>UX_FamilyMembers_NationalId</c>); a malformed one is still only a warning (FR-BEN-005).
/// </para>
/// <para>
/// FR-BEN-005's date-of-birth rule moved here from <see cref="Beneficiary"/> unchanged: derived from the national id when
/// none is given at creation; on an identity edit re-derived only when the old value was itself derived or absent; with an
/// unchanged id the sent value is applied as typed.
/// </para>
/// </summary>
internal sealed class FamilyMember : Entity, IAuditable
{
    public const string NumberPrefix = "BEN_FAM";
    public const int NumberWidth = 6;

    private FamilyMember()
    {
    }

    public Guid FamilyId { get; private set; }
    public string MemberNumber { get; private set; } = null!;
    public string FullNameAr { get; private set; } = null!;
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

    /// <summary>Health data is sensitive (plan §6): read and written only with <c>Inventory.Beneficiaries.Members.Health</c>.</summary>
    public Guid? HealthStatusId { get; private set; }

    public bool HasDisability { get; private set; }
    public string? HealthNotes { get; private set; }
    public MemberStatus Status { get; private set; }
    public DateOnly? StatusDate { get; private set; }
    public string? StatusReason { get; private set; }
    public string? Notes { get; private set; }

    /// <summary><paramref name="nationalId"/> is normalised here; <paramref name="dateOfBirth"/>, when given, is treated as
    /// hand-typed. A head is created with <see cref="FamilyRelation.Head"/> whatever was sent.</summary>
    public static FamilyMember Create(
        Guid familyId, string memberNumber, string fullNameAr, FamilyRelation relation, string? relationOther, bool isHead,
        Gender? gender, string? nationalId, DateOnly? dateOfBirth, string? phone, bool isOrphan, string? notes, DateOnly today)
    {
        if (familyId == Guid.Empty)
        {
            throw new ArgumentException("A family is required.", nameof(familyId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(memberNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullNameAr);

        string? normalised = EgyptianNationalId.Normalize(nationalId);
        DateOnly? effectiveDateOfBirth = dateOfBirth;
        if (effectiveDateOfBirth is null && normalised is not null && EgyptianNationalId.TryParse(normalised, today, out NationalIdInfo parsed))
        {
            effectiveDateOfBirth = parsed.DateOfBirth;
        }

        var member = new FamilyMember
        {
            FamilyId = familyId,
            MemberNumber = memberNumber,
            FullNameAr = fullNameAr,
            IsHead = isHead,
            Gender = gender,
            NationalId = normalised,
            DateOfBirth = effectiveDateOfBirth,
            Phone = phone,
            IsOrphan = isOrphan,
            Notes = notes,
            Status = MemberStatus.Active,
        };
        member.SetRelationCore(isHead ? FamilyRelation.Head : relation, isHead ? null : relationOther);
        return member;
    }

    /// <summary>The personal fields (plan §4.2). The relation is changed here only for a non-head; the head's relation
    /// changes only through the head change (A4).</summary>
    public void UpdateDetails(
        string fullNameAr, FamilyRelation relation, string? relationOther, Gender? gender, string? nationalId,
        DateOnly? dateOfBirth, string? phone, bool isOrphan, Guid? educationStatusId, string? educationDetail,
        Guid? workStatusId, string? occupation, string? notes, DateOnly today)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullNameAr);
        string? normalised = EgyptianNationalId.Normalize(nationalId);
        bool nationalIdChanging = !string.Equals(NationalId, normalised, StringComparison.Ordinal);

        if (nationalIdChanging)
        {
            bool wasDerivedOrAbsent = DateOfBirth is null
                || NationalId is not null && EgyptianNationalId.TryParse(NationalId, today, out NationalIdInfo old) && DateOfBirth == old.DateOfBirth;

            if (wasDerivedOrAbsent && normalised is not null && EgyptianNationalId.TryParse(normalised, today, out NationalIdInfo parsed))
            {
                DateOfBirth = parsed.DateOfBirth;
            }

            // else: a hand-typed value survives an identity edit it didn't ask for, or the new id failed to parse.
        }
        else
        {
            DateOfBirth = dateOfBirth;
        }

        FullNameAr = fullNameAr;
        NationalId = normalised;
        Gender = gender;
        Phone = phone;
        IsOrphan = isOrphan;
        EducationStatusId = educationStatusId;
        EducationDetail = educationDetail;
        WorkStatusId = workStatusId;
        Occupation = occupation;
        Notes = notes;
        if (!IsHead)
        {
            SetRelationCore(relation, relationOther);
        }
    }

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
    /// <c>FamilyMember.HeadMustBeReplaced</c>). Back to Active clears the date and reason.</summary>
    public void ChangeStatus(MemberStatus status, DateOnly? date, string? reason)
    {
        if (IsHead && status != MemberStatus.Active)
        {
            throw new InvalidOperationException("The head must be replaced before leaving or dying.");
        }

        Status = status;
        StatusDate = status == MemberStatus.Active ? null : date;
        StatusReason = status == MemberStatus.Active ? null : reason;
    }

    /// <summary>A4 (plan §4.3): this member becomes the head - Active only.</summary>
    public void MakeHead()
    {
        if (Status != MemberStatus.Active)
        {
            throw new InvalidOperationException("Only an active member can become the head.");
        }

        IsHead = true;
        SetRelationCore(FamilyRelation.Head, null);
    }

    /// <summary>A4: the old head steps down - an ordinary member with a new relation to the new head, or Deceased / Left.</summary>
    public void StepDown(FamilyRelation relation, string? relationOther, MemberStatus status, DateOnly? date, string? reason)
    {
        IsHead = false;
        SetRelationCore(relation == FamilyRelation.Head ? FamilyRelation.Other : relation, relationOther);
        ChangeStatus(status, date, reason);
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
    public void MoveTo(Guid familyId, FamilyRelation relation, string? relationOther)
    {
        if (familyId == Guid.Empty)
        {
            throw new ArgumentException("A family is required.", nameof(familyId));
        }

        FamilyId = familyId;
        IsHead = false;
        SetRelationCore(relation == FamilyRelation.Head ? FamilyRelation.Other : relation, relationOther);
    }

    public string RelationAr => FamilyLabels.RelationAr(Relation, RelationOther);

    private void SetRelationCore(FamilyRelation relation, string? relationOther)
    {
        Relation = relation;
        RelationOther = relation == FamilyRelation.Other ? relationOther : null;
    }
}
