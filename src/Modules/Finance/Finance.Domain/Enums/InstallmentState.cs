namespace Finance.Domain.Enums;

/// <summary>Stored state of a schedule row. Paid / PartiallyPaid / Overdue are derived on read from
/// <c>PaidAmount</c> and <c>DueDate</c> (F0 disagreement 6), never stored.</summary>
internal enum InstallmentState : byte
{
    Open = 1,
    Suspended = 2,
    Cancelled = 3,
    Waived = 4,
}
