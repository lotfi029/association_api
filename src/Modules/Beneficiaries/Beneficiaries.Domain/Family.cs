using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>
/// FC A1 (FAMILY-FINAL-ERD v4 §3.1): the FAMILY - the household and unit of aid. Table <c>ben."Families"</c> (renamed from
/// FAM's <c>ben."Beneficiaries"</c> in <c>FamilyRenameV1</c>; same rows, same ids), so every <c>FamilyId</c> in Inventory,
/// Kitchen and Finance keeps pointing at it. <see cref="FamilyNumber"/> stays server-generated (<c>BEN_0001</c>, the
/// <c>ben_number_seq</c> sequence). The people are <see cref="Beneficiary"/> rows; the social status is personal (moved to
/// the head by the migration, decision S1/F6).
/// <para>
/// <b>State:</b> <see cref="Status"/> (Active · Waiting · Suspended · Inactive) is the only thing written. The inherited
/// <c>IsActive</c> is a STORED GENERATED column (<c>"Status" &lt;&gt; 4</c>, RUN-STATE D-3) - read by every link guard and
/// filter as before, never written: Waiting and Suspended are still "active" for aid (W2; Suspended only warns in the
/// pickers), Inactive refuses new links.
/// </para>
/// </summary>
internal sealed class Family : Entity, IAuditable
{
    public const int IncomeSourcesMax = 300;
    public const int StatusReasonMax = 300;

    private Family()
    {
    }

    public string FamilyNumber { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string? Phone { get; private set; }

    /// <summary>BS-A2 (change #7): optional; <see cref="BeneficiaryPriority"/>. The case types are <see cref="FamilyCaseType"/>
    /// link rows.</summary>
    public Guid? PriorityId { get; private set; }

    /// <summary>The DECLARED household size; the registered people are counted from <see cref="Beneficiary"/>.</summary>
    public int? DeclaredHouseholdSize { get; private set; }

    public string? Address { get; private set; }
    public string? Notes { get; private set; }
    public DateOnly RegisteredOn { get; private set; }

    /// <summary>FAM-A1 (O2): the family's income.</summary>
    public Guid? IncomeStatusId { get; private set; }

    public decimal? MonthlyIncome { get; private set; }
    public string? IncomeSources { get; private set; }

    /// <summary>FAM-A1 (plan §4.5): the family this one was merged into; null otherwise.</summary>
    public Guid? MergedIntoId { get; private set; }

    public FamilyStatus Status { get; private set; } = FamilyStatus.Active;
    public DateOnly? StatusSince { get; private set; }
    public string? StatusReason { get; private set; }

    public static Family Create(
        string familyNumber, string nameAr, string? phone, Guid? priorityId, int? declaredHouseholdSize,
        string? address, string? notes, DateOnly registeredOn, Guid? incomeStatusId, decimal? monthlyIncome, string? incomeSources)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(familyNumber);
        var family = new Family { FamilyNumber = familyNumber, RegisteredOn = registeredOn, StatusSince = registeredOn };
        family.Update(nameAr, phone, priorityId, declaredHouseholdSize, address, notes, incomeStatusId, monthlyIncome, incomeSources);
        return family;
    }

    /// <summary>The family-level fields only - people have their own endpoints.</summary>
    public void Update(
        string nameAr, string? phone, Guid? priorityId, int? declaredHouseholdSize, string? address,
        string? notes, Guid? incomeStatusId, decimal? monthlyIncome, string? incomeSources)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        if (monthlyIncome is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(monthlyIncome), "The monthly income cannot be negative.");
        }

        NameAr = nameAr;
        Phone = phone;
        PriorityId = priorityId;
        DeclaredHouseholdSize = declaredHouseholdSize;
        Address = address;
        Notes = notes;
        IncomeStatusId = incomeStatusId;
        MonthlyIncome = monthlyIncome;
        IncomeSources = incomeSources;
    }

    /// <summary>A4 (plan §4.3): «تحديث اسم الأسرة إلى اسم رب الأسرة الجديد».</summary>
    public void Rename(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
    }

    /// <summary>FC A1 (ERD rule 12): the family's state, with the date it took effect and a reason (required for every
    /// state but Active - the handler's 400). <see cref="FamilyStatus.Waiting"/> is set only when a user asks for it
    /// (W3), never automatically.</summary>
    public void ChangeStatus(FamilyStatus status, DateOnly since, string? reason)
    {
        Status = status;
        StatusSince = since;
        StatusReason = status == FamilyStatus.Active ? null : reason;
        SetActive(status != FamilyStatus.Inactive);
    }

    /// <summary>A4 (plan §4.5): the source of a merge - inactive, pointing at the target, never deleted.</summary>
    public void MarkMergedInto(Guid intoFamilyId, DateOnly today)
    {
        if (intoFamilyId == Guid.Empty || intoFamilyId == Id)
        {
            throw new ArgumentException("A different family is required.", nameof(intoFamilyId));
        }

        MergedIntoId = intoFamilyId;
        ChangeStatus(FamilyStatus.Inactive, today, "دمج في أسرة أخرى");
    }
}
