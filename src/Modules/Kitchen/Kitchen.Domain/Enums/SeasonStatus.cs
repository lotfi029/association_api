namespace Kitchen.Domain.Enums;

/// <summary>SE-A1 (N1): Planned → Active → Closed. At most one Active season per kitchen.</summary>
internal enum SeasonStatus : byte
{
    Planned = 1,
    Active = 2,
    Closed = 3,
}
