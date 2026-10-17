using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>FR-BEN-001. <see cref="BeneficiaryNumber"/> is server-generated (<c>BEN_0001</c>,
/// N9's sequence), never entered by hand. <see cref="NationalId"/> is optional; structural
/// validation (<see cref="EgyptianNationalId"/>) is a warning, never a rejection here - unlike
/// Hr's Employee, a malformed national id must not block registering someone who needs
/// assistance. FR-BEN-005's derived-date-of-birth rule mirrors <c>Hr.Domain.Identity.Employee</c>'s
/// own mechanism in substance (re-derive only when the current value is itself derived from the
/// OLD id, or absent; never overwrite a hand-typed value; a parse failure of the new id changes
/// nothing) but not in method shape - see <see cref="Update"/>'s own doc comment for why Employee's
/// split between a plain <c>Update</c> and a separate <c>UpdateIdentity</c> does not carry over
/// unchanged.</summary>
internal sealed class Beneficiary : Entity, IAuditable
{
    private Beneficiary()
    {
    }

    private Beneficiary(
        string beneficiaryNumber, string fullNameAr, string? nationalId,
        DateOnly? dateOfBirth, string? phone, Guid socialStatusId, Guid? priorityId, int? householdSize,
        string? address, string? notes, DateOnly registeredOn)
    {
        BeneficiaryNumber = beneficiaryNumber;
        FullNameAr = fullNameAr;
        NationalId = nationalId;
        DateOfBirth = dateOfBirth;
        Phone = phone;
        SocialStatusId = socialStatusId;
        PriorityId = priorityId;
        HouseholdSize = householdSize;
        Address = address;
        Notes = notes;
        RegisteredOn = registeredOn;
    }

    public string BeneficiaryNumber { get; private set; } = null!;
    public string FullNameAr { get; private set; } = null!;
    public string? NationalId { get; private set; }
    public DateOnly? DateOfBirth { get; private set; }
    public string? Phone { get; private set; }
    public Guid SocialStatusId { get; private set; }
    /// <summary>BS-A2 (change #7): optional; <see cref="BeneficiaryPriority"/>. The case types (change #8, many) are
    /// <see cref="BeneficiaryCaseType"/> link rows, not a column here.</summary>
    public Guid? PriorityId { get; private set; }
    public int? HouseholdSize { get; private set; }
    public string? Address { get; private set; }
    public string? Notes { get; private set; }
    public DateOnly RegisteredOn { get; private set; }

    /// <summary>FR-BEN-005: <paramref name="dateOfBirth"/> is used only when explicitly given and
    /// no derivation is possible/given - an explicit value at creation is treated as hand-typed
    /// (never later silently overwritten by a re-derivation, per <see cref="Update"/>'s own
    /// logic). When absent, derived from <paramref name="nationalId"/> if it parses; a
    /// structurally invalid id is a warning, not a rejection - the beneficiary is still
    /// created.</summary>
    public static Beneficiary Create(
        string beneficiaryNumber, string fullNameAr, string? nationalId,
        DateOnly? dateOfBirth, string? phone, Guid socialStatusId, Guid? priorityId, int? householdSize,
        string? address, string? notes, DateOnly registeredOn, DateOnly today)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(beneficiaryNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullNameAr);

        DateOnly? effectiveDateOfBirth = dateOfBirth;
        if (effectiveDateOfBirth is null && nationalId is not null && EgyptianNationalId.TryParse(nationalId, today, out NationalIdInfo parsed))
        {
            effectiveDateOfBirth = parsed.DateOfBirth;
        }

        return new Beneficiary(
            beneficiaryNumber, fullNameAr, nationalId, effectiveDateOfBirth, phone, socialStatusId,
            priorityId, householdSize, address, notes, registeredOn);
    }

    /// <summary>FR-BEN-005's own re-derivation rule, matching <c>Employee</c>'s actual split
    /// between its plain <c>Update</c> (sets <c>DateOfBirth</c> from whatever the caller sends,
    /// unconditionally) and its separate <c>UpdateIdentity</c> (re-derives only when the OLD value
    /// was itself derived or absent, and never takes a <c>dateOfBirth</c> parameter at all) - see
    /// this project's own N5 correction note. Beneficiary has no such split method, so the single
    /// re-derivation check below is keyed on whether <paramref name="nationalId"/> is actually
    /// CHANGING, not on whether this call touches any field at all: an edit that leaves
    /// <see cref="NationalId"/> unchanged applies <paramref name="dateOfBirth"/> directly (an
    /// unrelated edit survives, and this is also how a hand-typed override is set in the first
    /// place); an edit that changes it re-derives only when the current value was itself derived
    /// from the OLD id (or absent), leaving a genuinely hand-typed value alone even though the id
    /// changed, and leaving an unparseable new id's target value exactly as it was.</summary>
    public void Update(
        string fullNameAr, string? nationalId, DateOnly? dateOfBirth, string? phone,
        Guid socialStatusId, Guid? priorityId, int? householdSize, string? address, string? notes, DateOnly today)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullNameAr);

        bool nationalIdChanging = !string.Equals(NationalId, nationalId, StringComparison.Ordinal);

        if (nationalIdChanging)
        {
            bool wasDerivedOrAbsent = DateOfBirth is null
                || NationalId is not null && EgyptianNationalId.TryParse(NationalId, today, out NationalIdInfo old) && DateOfBirth == old.DateOfBirth;

            if (wasDerivedOrAbsent && nationalId is not null && EgyptianNationalId.TryParse(nationalId, today, out NationalIdInfo parsed))
            {
                DateOfBirth = parsed.DateOfBirth;
            }

            // else: either a hand-typed value survives an identity edit it didn't ask for, or the
            // new id failed to parse - DateOfBirth is left exactly as it was either way.
        }
        else
        {
            DateOfBirth = dateOfBirth;
        }

        FullNameAr = fullNameAr;
        Phone = phone;
        SocialStatusId = socialStatusId;
        PriorityId = priorityId;
        HouseholdSize = householdSize;
        Address = address;
        Notes = notes;
        NationalId = nationalId;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
