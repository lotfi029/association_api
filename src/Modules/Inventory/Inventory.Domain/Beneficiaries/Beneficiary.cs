using SharedKernel;

namespace Inventory.Domain.Beneficiaries;

/// <summary>FR-BEN-001. <see cref="BeneficiaryNumber"/> is server-generated (<c>BEN_0001</c>,
/// N9's sequence), never entered by hand. <see cref="NationalId"/> is optional - FR-BEN-005's
/// derived-date-of-birth rule and the structural-validation-as-warning behavior are N5's job, not
/// this properties-only aggregate's.</summary>
internal sealed class Beneficiary : Entity, IAuditable
{
    private Beneficiary()
    {
    }

    private Beneficiary(
        string beneficiaryNumber, string fullNameAr, string? fullNameEn, string? nationalId,
        DateOnly? dateOfBirth, string? phone, Guid socialStatusId, Guid caseTypeId, int? householdSize,
        string? address, string? notes, DateOnly registeredOn)
    {
        BeneficiaryNumber = beneficiaryNumber;
        FullNameAr = fullNameAr;
        FullNameEn = fullNameEn;
        NationalId = nationalId;
        DateOfBirth = dateOfBirth;
        Phone = phone;
        SocialStatusId = socialStatusId;
        CaseTypeId = caseTypeId;
        HouseholdSize = householdSize;
        Address = address;
        Notes = notes;
        RegisteredOn = registeredOn;
    }

    public string BeneficiaryNumber { get; private set; } = null!;
    public string FullNameAr { get; private set; } = null!;
    public string? FullNameEn { get; private set; }
    public string? NationalId { get; private set; }
    public DateOnly? DateOfBirth { get; private set; }
    public string? Phone { get; private set; }
    public Guid SocialStatusId { get; private set; }
    public Guid CaseTypeId { get; private set; }
    public int? HouseholdSize { get; private set; }
    public string? Address { get; private set; }
    public string? Notes { get; private set; }
    public DateOnly RegisteredOn { get; private set; }

    public static Beneficiary Create(
        string beneficiaryNumber, string fullNameAr, string? fullNameEn, string? nationalId,
        DateOnly? dateOfBirth, string? phone, Guid socialStatusId, Guid caseTypeId, int? householdSize,
        string? address, string? notes, DateOnly registeredOn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(beneficiaryNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullNameAr);
        return new Beneficiary(
            beneficiaryNumber, fullNameAr, fullNameEn, nationalId, dateOfBirth, phone, socialStatusId,
            caseTypeId, householdSize, address, notes, registeredOn);
    }

    public void Update(
        string fullNameAr, string? fullNameEn, string? nationalId, DateOnly? dateOfBirth, string? phone,
        Guid socialStatusId, Guid caseTypeId, int? householdSize, string? address, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullNameAr);
        FullNameAr = fullNameAr;
        FullNameEn = fullNameEn;
        NationalId = nationalId;
        DateOfBirth = dateOfBirth;
        Phone = phone;
        SocialStatusId = socialStatusId;
        CaseTypeId = caseTypeId;
        HouseholdSize = householdSize;
        Address = address;
        Notes = notes;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
