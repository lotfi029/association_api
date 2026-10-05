namespace Finance.Domain.Enums;

/// <summary>Rev. 2 table 9: why the contact was made.</summary>
internal enum ContactReason : byte
{
    Overdue = 1,
    DueThisMonth = 2,
    EndingSoon = 3,
    Other = 4,
}
