namespace Finance.Domain.Enums;

/// <summary>Rev. 2 table 14.
/// RAP (2026-12): retired with payroll posting. Every value stays - stored as a number, a removed value would make old rows
/// unreadable.</summary>
internal enum PayrollStatus : byte
{
    Draft = 1,
    Posted = 2,
    Reversed = 3,
}
