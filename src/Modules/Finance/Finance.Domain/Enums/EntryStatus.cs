namespace Finance.Domain.Enums;

/// <summary>Rev. 2 table 10: the simple-entry workflow.</summary>
internal enum EntryStatus : byte
{
    Draft = 1,
    Pending = 2,
    Approved = 3,
    Rejected = 4,
    Cancelled = 5,
    Reversed = 6,
}
