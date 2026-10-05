using Finance.Domain.Enums;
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

    public static PayrollPosting Create(string number, int year, int month, Guid createdBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        if (month is < 1 or > 12 || year is < 2000 or > 2100)
        {
            throw new ArgumentOutOfRangeException(nameof(month), "A payroll month is a real month.");
        }

        return new PayrollPosting { Number = number, Year = year, Month = month, Status = PayrollStatus.Draft, CreatedBy = createdBy };
    }

    public void SetTotals(IEnumerable<PayrollPostingLine> lines)
    {
        Expect(PayrollStatus.Draft);
        List<PayrollPostingLine> all = [.. lines];
        Gross = all.Sum(l => l.Gross);
        Insurance = all.Sum(l => l.Insurance);
        Tax = all.Sum(l => l.Tax);
        Other = all.Sum(l => l.Other);
        EmployerShare = all.Sum(l => l.EmployerShare);
        Net = all.Sum(l => l.Net);
    }

    /// <summary>SR-8.4: "no salaries this month" - posted with no lines and no documents.</summary>
    public void MarkNoPayroll(Guid employeeId, DateTime nowUtc)
    {
        Expect(PayrollStatus.Draft);
        NoPayroll = true;
        Gross = Insurance = Tax = Other = EmployerShare = Net = 0;
        Status = PayrollStatus.Posted;
        PostedBy = employeeId;
        PostedAtUtc = nowUtc;
    }

    public void Post(Guid employeeId, DateTime nowUtc)
    {
        Expect(PayrollStatus.Draft);
        Status = PayrollStatus.Posted;
        PostedBy = employeeId;
        PostedAtUtc = nowUtc;
    }

    public void Reverse(Guid employeeId, DateTime nowUtc, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Expect(PayrollStatus.Posted);
        Status = PayrollStatus.Reversed;
        ReversedBy = employeeId;
        ReversedAtUtc = nowUtc;
        ReverseReason = reason;
    }

    private void Expect(PayrollStatus status)
    {
        if (Status != status)
        {
            throw new InvalidOperationException($"Expected payroll status {status}, found {Status}.");
        }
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

    public static PayrollPostingLine Create(Guid postingId, Guid departmentId, string departmentName, int headcount, Guid fundId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(departmentName);
        return new PayrollPostingLine
        {
            PostingId = postingId,
            DepartmentId = departmentId,
            DepartmentName = departmentName,
            Headcount = Math.Max(0, headcount),
            FundId = fundId,
        };
    }

    public void SetAmounts(decimal gross, decimal insurance, decimal tax, decimal other, decimal employerShare, Guid fundId)
    {
        if (gross < 0 || insurance < 0 || tax < 0 || other < 0 || employerShare < 0 || gross - insurance - tax - other < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(gross), "Amounts are not negative and net pay is not negative.");
        }

        Gross = gross;
        Insurance = insurance;
        Tax = tax;
        Other = other;
        EmployerShare = employerShare;
        Net = gross - insurance - tax - other;
        FundId = fundId;
    }

    public void LinkTransaction(Guid transactionId) => TransactionId = transactionId;
}
