namespace Finance.Domain.Enums;

/// <summary>Rev. 2 §2: the sheet status, computed on read (never stored).</summary>
internal enum LoanDisplayStatus : byte
{
    NotStarted = 1,
    Regular = 2,
    Late = 3,
    Paid = 4,
    WrittenOff = 5,
    Cancelled = 6,
}
