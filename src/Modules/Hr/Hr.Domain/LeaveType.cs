using Hr.Domain.Errors;
using SharedKernel;

namespace Hr.Domain;

/// <summary>FR-LVE-001. <see cref="NameAr"/> uniqueness is validated by the caller, not here -
/// checking needs a query, which this pure type cannot make.</summary>
internal sealed class LeaveType
{
    private LeaveType()
    {
    }

    private LeaveType(
        string nameAr, string? nameEn, bool isPaid, bool requiresApproval, bool allowsHalfDay,
        decimal annualBalanceDays)
    {
        NameAr = nameAr;
        NameEn = nameEn;
        IsPaid = isPaid;
        RequiresApproval = requiresApproval;
        AllowsHalfDay = allowsHalfDay;
        AnnualBalanceDays = annualBalanceDays;
        IsActive = true;
    }

    public int Id { get; private set; }
    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
    public bool IsPaid { get; private set; }
    public bool RequiresApproval { get; private set; }
    public bool AllowsHalfDay { get; private set; }

    /// <summary>0 = unlimited.</summary>
    public decimal AnnualBalanceDays { get; private set; }
    public bool IsActive { get; private set; }

    /// <summary>FR-LVE-001. Created active; <see cref="AnnualBalanceDays"/> of 0 means unlimited -
    /// a negative value is rejected, zero is not.</summary>
    public static Result<LeaveType> Create(
        string nameAr, string? nameEn, bool isPaid, bool requiresApproval, bool allowsHalfDay,
        decimal annualBalanceDays)
    {
        Error? nameError = ValidateName(nameAr);
        if (nameError is not null)
        {
            return Result.Failure<LeaveType>(nameError);
        }

        Error? balanceError = ValidateBalance(annualBalanceDays);
        if (balanceError is not null)
        {
            return Result.Failure<LeaveType>(balanceError);
        }

        return new LeaveType(
            nameAr.Trim(), string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim(),
            isPaid, requiresApproval, allowsHalfDay, annualBalanceDays);
    }

    /// <summary>FR-LVE-001. All seven managed fields, including <see cref="IsActive"/> - there is
    /// no separate deactivate permission for leave types (only View/Create/Update).</summary>
    public Result Update(
        string nameAr, string? nameEn, bool isPaid, bool requiresApproval, bool allowsHalfDay,
        decimal annualBalanceDays, bool isActive)
    {
        Error? nameError = ValidateName(nameAr);
        if (nameError is not null)
        {
            return Result.Failure(nameError);
        }

        Error? balanceError = ValidateBalance(annualBalanceDays);
        if (balanceError is not null)
        {
            return Result.Failure(balanceError);
        }

        NameAr = nameAr.Trim();
        NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim();
        IsPaid = isPaid;
        RequiresApproval = requiresApproval;
        AllowsHalfDay = allowsHalfDay;
        AnnualBalanceDays = annualBalanceDays;
        IsActive = isActive;
        return Result.Success();
    }

    private static Error? ValidateName(string nameAr) =>
        string.IsNullOrWhiteSpace(nameAr) ? LookupErrors.NameRequired : null;

    private static Error? ValidateBalance(decimal annualBalanceDays) =>
        annualBalanceDays < 0 ? LookupErrors.BalanceNegative : null;
}
