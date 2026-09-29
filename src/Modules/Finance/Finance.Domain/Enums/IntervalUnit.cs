namespace Finance.Domain.Enums;

/// <summary>D-FIN-15: a sponsorship period is an interval unit × a count.</summary>
internal enum IntervalUnit : byte
{
    Day = 1,
    Week = 2,
    Month = 3,
    Year = 4,
}
