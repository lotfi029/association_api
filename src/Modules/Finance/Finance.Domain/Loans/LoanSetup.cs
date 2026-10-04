using SharedKernel;

namespace Finance.Domain.Loans;

/// <summary>Rev. 2 table 1 - «المراكز» (sheet tab الإعدادات). The active name is unique.</summary>
internal sealed class LoanCenter : Entity, IAuditable
{
    private LoanCenter()
    {
    }

    public string NameAr { get; private set; } = null!;

    public static LoanCenter Create(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new LoanCenter { NameAr = nameAr };
    }

    public void Rename(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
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

    public static LoanVillage Create(Guid centerId, string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new LoanVillage { CenterId = centerId, NameAr = nameAr };
    }

    public void Update(Guid centerId, string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        CenterId = centerId;
        NameAr = nameAr;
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

    public static LoanProject Create(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new LoanProject { NameAr = nameAr };
    }

    public void Rename(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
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

    public static LoanProduct Create(string nameAr, decimal amount, decimal discountRate, int months, string? notes)
    {
        var product = new LoanProduct();
        product.Set(nameAr, amount, discountRate, months, notes);
        return product;
    }

    public void Update(string nameAr, decimal amount, decimal discountRate, int months, string? notes)
    {
        if (IsLocked)
        {
            throw new InvalidOperationException("A product used by a loan cannot change.");
        }

        Set(nameAr, amount, discountRate, months, notes);
    }

    /// <summary>A locked product can still be activated or deactivated (SR-5.5), nothing else.</summary>
    public void SetActiveState(bool active) => SetActive(active);

    public void Lock() => IsLocked = true;

    private void Set(string nameAr, decimal amount, decimal discountRate, int months, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        LoanTermsResult terms = LoanMath.Terms(amount, discountRate, months);
        NameAr = nameAr;
        Amount = amount;
        DiscountRate = discountRate;
        Months = months;
        Notes = notes;
        NetDue = terms.NetDue;
        Installment = terms.Installment;
        LastInstallment = terms.LastInstallment;
    }
}

/// <summary>
/// Rev. 2 table 5 - «المستفيدون» of the loan sheet. The national ID is 14 digits and unique per person (one borrower,
/// many loans over time). The village must belong to the center (checked by the caller: 400
/// <c>Loan.VillageNotInCenter</c>). <see cref="BeneficiaryId"/> is an optional bare Guid into <c>ben</c> (Q-L9).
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
    public Guid? BeneficiaryId { get; private set; }
    public string? Notes { get; private set; }

    public static Borrower Create(
        string fullName, string nationalId, string? phone, Guid centerId, Guid villageId, Guid? beneficiaryId, string? notes)
    {
        var borrower = new Borrower();
        borrower.Update(fullName, nationalId, phone, centerId, villageId, beneficiaryId, notes);
        return borrower;
    }

    public void Update(string fullName, string nationalId, string? phone, Guid centerId, Guid villageId, Guid? beneficiaryId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        if (!LoanMath.IsNationalId(nationalId))
        {
            throw new ArgumentException("A national ID is exactly 14 digits.", nameof(nationalId));
        }

        FullName = fullName;
        NationalId = nationalId;
        Phone = phone;
        CenterId = centerId;
        VillageId = villageId;
        BeneficiaryId = beneficiaryId;
        Notes = notes;
    }

    public void SetActiveState(bool active) => SetActive(active);
}
