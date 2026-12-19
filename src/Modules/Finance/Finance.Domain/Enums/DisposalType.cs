namespace Finance.Domain.Enums;

/// <summary>Rev. 2 table 12 / SR-7.5.
/// RAP (2026-12): retired with fixed assets. Every value stays - stored as a number, a removed value would make old rows
/// unreadable.</summary>
internal enum DisposalType : byte
{
    Sold = 1,
    Scrapped = 2,
    Donated = 3,
    Lost = 4,
}
