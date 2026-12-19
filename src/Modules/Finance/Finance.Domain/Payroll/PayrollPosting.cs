using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Payroll;

/// <summary>
/// Rev. 2 table 14 - «ترحيل الرواتب»: one month's salary sheet by department totals (no employee column).
/// <c>FinancialTransactions.PayrollPostingId</c> and <c>SimpleEntries.PayrollPostingId</c> point here (ON DELETE RESTRICT);
/// the position report still reads <see cref="ReversedAtUtc"/> for old owed entries.
/// RAP (2026-12): retired with payroll posting - properties only, kept so the table stays mapped (BR-007) and old
/// audit rows still name the type. The app no longer reads or writes it; the EF configuration is unchanged.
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
}

/// <summary>
/// Rev. 2 table 15: one HR department's totals in a sheet. <see cref="DepartmentId"/> is a bare Guid into <c>hr</c>.
/// RAP (2026-12): retired with payroll posting - properties only, kept so the table stays mapped (BR-007) and old
/// audit rows still name the type. The app no longer reads or writes it; the EF configuration is unchanged.
/// </summary>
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
}
