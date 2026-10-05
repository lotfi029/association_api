namespace Finance.Domain.Enums;

/// <summary>Rev. 2 table 9 / SR-5.14: the outcome of a contact.</summary>
internal enum ContactOutcome : byte
{
    Promised = 1,
    NoAnswer = 2,
    AlreadyPaid = 3,
    TravellingOrIll = 4,
    Refuses = 5,
    WillRenew = 6,
    WillStop = 7,
}
