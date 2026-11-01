using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>FR-BEN-001; FAM-A1 (FAMILIES-PLAN, option C): this row is now the FAMILY - the unit of aid - with the same table
/// and id as before, so every <c>BeneficiaryId</c> in Inventory, Kitchen and Finance keeps its meaning (now the family).
/// <see cref="BeneficiaryNumber"/> stays server-generated (<c>BEN_0001</c>). <see cref="FullNameAr"/> is the family name
/// («اسم الأسرة»). Personal identity (national id, date of birth) moved to the head <see cref="FamilyMember"/> in
/// <c>FamiliesV1</c>, together with FR-BEN-005's date-of-birth rule. <see cref="HouseholdSize"/> is the DECLARED size;
/// the registered members are counted from <see cref="FamilyMember"/>. <see cref="MergedIntoId"/> is set when this family
/// is merged into another (plan §4.5) - the family then stays inactive with its history.</summary>
internal sealed class Beneficiary : Entity, IAuditable
{
    public const int IncomeSourcesMax = 300;

    private Beneficiary()
    {
    }

    public string BeneficiaryNumber { get; private set; } = null!;
    public string FullNameAr { get; private set; } = null!;
    public string? Phone { get; private set; }
    public Guid SocialStatusId { get; private set; }
    /// <summary>BS-A2 (change #7): optional; <see cref="BeneficiaryPriority"/>. The case types (change #8, many) are
    /// <see cref="BeneficiaryCaseType"/> link rows, not a column here.</summary>
    public Guid? PriorityId { get; private set; }
    public int? HouseholdSize { get; private set; }
    public string? Address { get; private set; }
    public string? Notes { get; private set; }
    public DateOnly RegisteredOn { get; private set; }

    /// <summary>FAM-A1 (O2): the family's income - per family, never per member.</summary>
    public Guid? IncomeStatusId { get; private set; }
    public decimal? MonthlyIncome { get; private set; }
    public string? IncomeSources { get; private set; }

    /// <summary>FAM-A1 (plan §4.5): the family this one was merged into; null otherwise.</summary>
    public Guid? MergedIntoId { get; private set; }

    public static Beneficiary Create(
        string beneficiaryNumber, string fullNameAr, string? phone, Guid socialStatusId, Guid? priorityId, int? householdSize,
        string? address, string? notes, DateOnly registeredOn, Guid? incomeStatusId, decimal? monthlyIncome, string? incomeSources)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(beneficiaryNumber);
        var family = new Beneficiary { BeneficiaryNumber = beneficiaryNumber, RegisteredOn = registeredOn };
        family.Update(fullNameAr, phone, socialStatusId, priorityId, householdSize, address, notes, incomeStatusId, monthlyIncome, incomeSources);
        return family;
    }

    /// <summary>The family-level fields only (plan §4.1) - members have their own endpoints.</summary>
    public void Update(
        string fullNameAr, string? phone, Guid socialStatusId, Guid? priorityId, int? householdSize, string? address,
        string? notes, Guid? incomeStatusId, decimal? monthlyIncome, string? incomeSources)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullNameAr);
        if (monthlyIncome is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(monthlyIncome), "The monthly income cannot be negative.");
        }

        FullNameAr = fullNameAr;
        Phone = phone;
        SocialStatusId = socialStatusId;
        PriorityId = priorityId;
        HouseholdSize = householdSize;
        Address = address;
        Notes = notes;
        IncomeStatusId = incomeStatusId;
        MonthlyIncome = monthlyIncome;
        IncomeSources = incomeSources;
    }

    /// <summary>A4 (plan §4.3): «تحديث اسم الأسرة إلى اسم رب الأسرة الجديد».</summary>
    public void Rename(string fullNameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullNameAr);
        FullNameAr = fullNameAr;
    }

    /// <summary>A4 (plan §4.5): the source of a merge - inactive, pointing at the target, never deleted.</summary>
    public void MarkMergedInto(Guid intoFamilyId)
    {
        if (intoFamilyId == Guid.Empty || intoFamilyId == Id)
        {
            throw new ArgumentException("A different family is required.", nameof(intoFamilyId));
        }

        MergedIntoId = intoFamilyId;
        SetActive(false);
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
