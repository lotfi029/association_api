using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Loans;

/// <summary>Rev. 2 table 1 - «المراكز» (sheet tab الإعدادات). The active name is unique.</summary>
internal sealed class LoanCenter : Entity, IAuditable
{
    private LoanCenter()
    {
    }

    public string NameAr { get; private set; } = null!;

    public static Result<LoanCenter> Create(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new LoanCenter { NameAr = nameAr };
    }

    public Result Rename(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;

        return Result.Success();
    }

    public void SetActiveState(bool active) => SetActive(active);
}

/// <summary>Rev. 2 table 2 - «القرى». Each belongs to one center; the name is unique within its center.</summary>
internal sealed class LoanVillage : Entity, IAuditable
{
    private LoanVillage()
    {
    }

    public Guid CenterId { get; private set; }
    public string NameAr { get; private set; } = null!;

    public static Result<LoanVillage> Create(Guid centerId, string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new LoanVillage { CenterId = centerId, NameAr = nameAr };
    }

    public Result Update(Guid centerId, string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        CenterId = centerId;
        NameAr = nameAr;

        return Result.Success();
    }

    public void SetActiveState(bool active) => SetActive(active);
}

/// <summary>Rev. 2 table 3 - «المشروعات»: the activity a loan finances (بقالة، ماشية، خياطة …).</summary>
internal sealed class LoanProject : Entity, IAuditable
{
    private LoanProject()
    {
    }

    public string NameAr { get; private set; } = null!;

    public static Result<LoanProject> Create(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new LoanProject { NameAr = nameAr };
    }

    public Result Rename(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;

        return Result.Success();
    }

    public void SetActiveState(bool active) => SetActive(active);
}

/// <summary>
/// Rev. 2 table 4 - «أنواع التمويل» (SR-5.3). <see cref="NetDue"/>, <see cref="Installment"/> and
/// <see cref="LastInstallment"/> are computed by <see cref="LoanMath.Terms"/> and stored at save. Once a loan uses the
/// product <see cref="IsLocked"/> is set and its terms never change again (SR-5.5): the caller refuses an update with
/// 409 <c>Loan.ProductLocked</c>; a loan keeps its own copy of the terms anyway.
/// </summary>
internal sealed class LoanProduct : Entity, IAuditable
{
    private LoanProduct()
    {
    }

    public string NameAr { get; private set; } = null!;
    public decimal Amount { get; private set; }
    public decimal DiscountRate { get; private set; }
    public int Months { get; private set; }
    public string? Notes { get; private set; }
    public decimal NetDue { get; private set; }
    public decimal Installment { get; private set; }
    public decimal LastInstallment { get; private set; }
    public bool IsLocked { get; private set; }

    public static Result<LoanProduct> Create(string nameAr, decimal amount, decimal discountRate, int months, string? notes)
    {
        var product = new LoanProduct();
        Result set = product.Set(nameAr, amount, discountRate, months, notes);
        return set.IsFailure ? set.Error : product;
    }

    public Result Update(string nameAr, decimal amount, decimal discountRate, int months, string? notes)
    {
        if (IsLocked)
        {
            return LoanErrors.ProductLocked;
        }

        return Set(nameAr, amount, discountRate, months, notes);
    }

    /// <summary>A locked product can still be activated or deactivated (SR-5.5), nothing else.</summary>
    public void SetActiveState(bool active) => SetActive(active);

    public void Lock() => IsLocked = true;

    private Result Set(string nameAr, decimal amount, decimal discountRate, int months, string? notes)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        Result<LoanTermsResult> termsResult = LoanMath.Terms(amount, discountRate, months);
        if (termsResult.IsFailure)
        {
            return termsResult.Error;
        }

        LoanTermsResult terms = termsResult.Value!;
        NameAr = nameAr;
        Amount = amount;
        DiscountRate = discountRate;
        Months = months;
        Notes = notes;
        NetDue = terms.NetDue;
        Installment = terms.Installment;
        LastInstallment = terms.LastInstallment;

        return Result.Success();
    }
}

/// <summary>
/// Rev. 2 table 5 - «المستفيدون» of the loan sheet. The national ID is 14 digits and unique per person (one borrower,
/// many loans over time). The village must belong to the center (checked by the caller: 400
/// <c>Loan.VillageNotInCenter</c>). <see cref="FamilyId"/> is an optional bare Guid into <c>ben</c> (Q-L9).
/// </summary>
internal sealed class Borrower : Entity, IAuditable
{
    private Borrower()
    {
    }

    public string FullName { get; private set; } = null!;
    public string NationalId { get; private set; } = null!;
    public string? Phone { get; private set; }
    public Guid CenterId { get; private set; }
    public Guid VillageId { get; private set; }
    public Guid? FamilyId { get; private set; }
    public string? Notes { get; private set; }

    public static Result<Borrower> Create(
        string fullName, string nationalId, string? phone, Guid centerId, Guid villageId, Guid? beneficiaryId, string? notes)
    {
        var borrower = new Borrower();
        Result updated = borrower.Update(fullName, nationalId, phone, centerId, villageId, beneficiaryId, notes);
        return updated.IsFailure ? updated.Error : borrower;
    }

    public Result Update(string fullName, string nationalId, string? phone, Guid centerId, Guid villageId, Guid? beneficiaryId, string? notes)
    {
        if (DomainErrors.Blank(fullName))
        {
            return DomainErrors.NameRequired;
        }

        if (!LoanMath.IsNationalId(nationalId))
        {
            return DomainErrors.ValueInvalid;
        }

        FullName = fullName;
        NationalId = nationalId;
        Phone = phone;
        CenterId = centerId;
        VillageId = villageId;
        FamilyId = beneficiaryId;
        Notes = notes;

        return Result.Success();
    }

    public void SetActiveState(bool active) => SetActive(active);
}
