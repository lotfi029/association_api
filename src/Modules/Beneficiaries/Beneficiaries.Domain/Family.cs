using Beneficiaries.Domain.Errors;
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

    /// <summary>FC-FIX-2 (Part C): the family number - <c>BEN_0001</c> from <c>ben.ben_number_seq</c> (one place).</summary>
    public const string NumberSequence = "ben_number_seq";
    public const string NumberPrefix = "BEN";
    public const int NumberWidth = 4;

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

    // FC A2 (schema v5 §1): the standard address (D6: the governorate is required on create only - the handler's rule),
    // the two case flags, and the stored totals (always recomputed from the source rows, F8 - FamilyTotals).
    public Guid? GovernorateId { get; private set; }
    public Guid? CenterId { get; private set; }
    public Guid? VillageId { get; private set; }
    public bool? BenefitsFromFoodBank { get; private set; }
    public bool? HasRationCard { get; private set; }

    public int MembersCount { get; private set; }
    public decimal TotalIncome { get; private set; }
    public decimal TotalExpenses { get; private set; }
    public decimal NetIncome { get; private set; }
    public decimal? IncomePerCapita { get; private set; }
    public int TotalNeedsCount { get; private set; }
    public int OpenNeedsCount { get; private set; }
    public int WaitingLinesCount { get; private set; }
    public decimal OpenNeedsOneTimeCost { get; private set; }
    public decimal OpenNeedsMonthlyCost { get; private set; }

    /// <summary>FC A2: the address chain (a centre needs its governorate, a village its centre - CK_Families_AddressChain;
    /// the handler checks the parents match).</summary>
    public void SetAddress(Guid? governorateId, Guid? centerId, Guid? villageId)
    {
        GovernorateId = governorateId;
        CenterId = governorateId is null ? null : centerId;
        VillageId = CenterId is null ? null : villageId;
    }

    public void SetCaseFlags(bool? benefitsFromFoodBank, bool? hasRationCard)
    {
        BenefitsFromFoodBank = benefitsFromFoodBank;
        HasRationCard = hasRationCard;
    }

    /// <summary>FC A2 (F8, D4): the stored totals, from a fresh read of the source rows. <c>MonthlyIncome</c> = the total
    /// income once any income line exists (D4); otherwise the legacy typed value is kept untouched.</summary>
    public void ApplyTotals(
        int membersCount, decimal totalIncome, decimal totalExpenses, bool hasIncomeLines, int totalNeeds, int openNeeds,
        int waitingLines, decimal oneTimeCost, decimal monthlyCost)
    {
        MembersCount = membersCount;
        TotalIncome = totalIncome;
        TotalExpenses = totalExpenses;
        NetIncome = totalIncome - totalExpenses;
        IncomePerCapita = membersCount > 0 ? Math.Round(NetIncome / membersCount, 2, MidpointRounding.AwayFromZero) : null;
        if (hasIncomeLines)
        {
            MonthlyIncome = totalIncome;
        }

        TotalNeedsCount = totalNeeds;
        OpenNeedsCount = openNeeds;
        WaitingLinesCount = waitingLines;
        OpenNeedsOneTimeCost = oneTimeCost;
        OpenNeedsMonthlyCost = monthlyCost;
    }

    public static Result<Family> Create(
        string familyNumber, string nameAr, string? phone, Guid? priorityId, int? declaredHouseholdSize,
        string? address, string? notes, DateOnly registeredOn, Guid? incomeStatusId, decimal? monthlyIncome, string? incomeSources)
    {
        if (DomainErrors.Blank(familyNumber))
        {
            return DomainErrors.NumberRequired;
        }

        var family = new Family { FamilyNumber = familyNumber, RegisteredOn = registeredOn, StatusSince = registeredOn };
        Result updated = family.Update(nameAr, phone, priorityId, declaredHouseholdSize, address, notes, incomeStatusId, monthlyIncome, incomeSources);
        return updated.IsFailure ? updated.Error : family;
    }

    /// <summary>The family-level fields only - people have their own endpoints.</summary>
    public Result Update(
        string nameAr, string? phone, Guid? priorityId, int? declaredHouseholdSize, string? address,
        string? notes, Guid? incomeStatusId, decimal? monthlyIncome, string? incomeSources)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (monthlyIncome is < 0)
        {
            return DomainErrors.IncomeNegative;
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
        return Result.Success();
    }

    /// <summary>A4 (plan §4.3): «تحديث اسم الأسرة إلى اسم رب الأسرة الجديد».</summary>
    public Result Rename(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;
        return Result.Success();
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
    public Result MarkMergedInto(Guid intoFamilyId, DateOnly today)
    {
        if (intoFamilyId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (intoFamilyId == Id)
        {
            return FamilyErrors.SameFamily;
        }

        MergedIntoId = intoFamilyId;
        ChangeStatus(FamilyStatus.Inactive, today, "دمج في أسرة أخرى");
        return Result.Success();
    }
}
