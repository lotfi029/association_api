using Finance.Domain.Enums;
using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Payroll;

/// <summary>
/// Rev. 2 table 14 - «ترحيل الرواتب». One month's salary sheet, by department totals only (SR-8.5: no employee id or
/// name anywhere). Posting creates one net-pay Expense per fund and the E7 entries for what is owed; the account of each
/// fund's expense lives on the expense document itself (R7: no account column here). One live posting per month
/// (partial unique index on Year, Month where not Reversed).
/// </summary>
internal sealed class PayrollPosting : Entity, IAuditable
{
    private PayrollPosting()
    {
    }

    public string Number { get; private set; } = null!;
    public int Year { get; private set; }
    public int Month { get; private set; }
    public bool NoPayroll { get; private set; }
    public decimal Gross { get; private set; }
    public decimal Insurance { get; private set; }
    public decimal Tax { get; private set; }
    public decimal Other { get; private set; }
    public decimal EmployerShare { get; private set; }
    public decimal Net { get; private set; }
    public PayrollStatus Status { get; private set; }
    public Guid CreatedBy { get; private set; }
    public Guid? PostedBy { get; private set; }
    public DateTime? PostedAtUtc { get; private set; }
    public Guid? ReversedBy { get; private set; }
    public DateTime? ReversedAtUtc { get; private set; }
    public string? ReverseReason { get; private set; }

    public static Result<PayrollPosting> Create(string number, int year, int month, Guid createdBy)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (month is < 1 or > 12 || year is < 2000 or > 2100)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new PayrollPosting { Number = number, Year = year, Month = month, Status = PayrollStatus.Draft, CreatedBy = createdBy };
    }

    public Result SetTotals(IEnumerable<PayrollPostingLine> lines)
    {
        Result expectResult4 = Expect(PayrollStatus.Draft);
        if (expectResult4.IsFailure)
        {
            return expectResult4.Error;
        }

        List<PayrollPostingLine> all = [.. lines];
        Gross = all.Sum(l => l.Gross);
        Insurance = all.Sum(l => l.Insurance);
        Tax = all.Sum(l => l.Tax);
        Other = all.Sum(l => l.Other);
        EmployerShare = all.Sum(l => l.EmployerShare);
        Net = all.Sum(l => l.Net);

        return Result.Success();
    }

    /// <summary>SR-8.4: "no salaries this month" - posted with no lines and no documents.</summary>
    public Result MarkNoPayroll(Guid employeeId, DateTime nowUtc)
    {
        Result expectResult3 = Expect(PayrollStatus.Draft);
        if (expectResult3.IsFailure)
        {
            return expectResult3.Error;
        }

        NoPayroll = true;
        Gross = Insurance = Tax = Other = EmployerShare = Net = 0;
        Status = PayrollStatus.Posted;
        PostedBy = employeeId;
        PostedAtUtc = nowUtc;

        return Result.Success();
    }

    public Result Post(Guid employeeId, DateTime nowUtc)
    {
        Result expectResult2 = Expect(PayrollStatus.Draft);
        if (expectResult2.IsFailure)
        {
            return expectResult2.Error;
        }

        Status = PayrollStatus.Posted;
        PostedBy = employeeId;
        PostedAtUtc = nowUtc;

        return Result.Success();
    }

    public Result Reverse(Guid employeeId, DateTime nowUtc, string reason)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Result expectResult = Expect(PayrollStatus.Posted);
        if (expectResult.IsFailure)
        {
            return expectResult.Error;
        }

        Status = PayrollStatus.Reversed;
        ReversedBy = employeeId;
        ReversedAtUtc = nowUtc;
        ReverseReason = reason;

        return Result.Success();
    }

    private Result Expect(PayrollStatus status)
    {
        if (Status != status)
        {
            return PayrollErrors.NotDraft;
        }

        return Result.Success();
    }
}

/// <summary>Rev. 2 table 15: one HR department's totals. <see cref="DepartmentId"/> is a bare Guid into <c>hr</c> and
/// <see cref="DepartmentName"/> a snapshot. Net = Gross − Insurance − Tax − Other (a database CHECK too).</summary>
internal sealed class PayrollPostingLine : Entity, IAuditable
{
    private PayrollPostingLine()
    {
    }

    public Guid PostingId { get; private set; }
    public Guid DepartmentId { get; private set; }
    public string DepartmentName { get; private set; } = null!;
    public int Headcount { get; private set; }
    public decimal Gross { get; private set; }
    public decimal Insurance { get; private set; }
    public decimal Tax { get; private set; }
    public decimal Other { get; private set; }
    public decimal EmployerShare { get; private set; }
    public decimal Net { get; private set; }
    public Guid FundId { get; private set; }
    public Guid? TransactionId { get; private set; }

    public static Result<PayrollPostingLine> Create(Guid postingId, Guid departmentId, string departmentName, int headcount, Guid fundId)
    {
        if (DomainErrors.Blank(departmentName))
        {
            return DomainErrors.NameRequired;
        }

        return new PayrollPostingLine
        {
            PostingId = postingId,
            DepartmentId = departmentId,
            DepartmentName = departmentName,
            Headcount = Math.Max(0, headcount),
            FundId = fundId,
        };
    }

    public Result SetAmounts(decimal gross, decimal insurance, decimal tax, decimal other, decimal employerShare, Guid fundId)
    {
        if (gross < 0 || insurance < 0 || tax < 0 || other < 0 || employerShare < 0 || gross - insurance - tax - other < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Gross = gross;
        Insurance = insurance;
        Tax = tax;
        Other = other;
        EmployerShare = employerShare;
        Net = gross - insurance - tax - other;
        FundId = fundId;

        return Result.Success();
    }

    public void LinkTransaction(Guid transactionId) => TransactionId = transactionId;
}
