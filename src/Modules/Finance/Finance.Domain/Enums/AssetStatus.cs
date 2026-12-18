namespace Finance.Domain.Enums;

/// <summary>Rev. 2 table 12.
/// RAP (2026-12): retired with fixed assets. Every value stays - stored as a number, a removed value would make old rows
/// unreadable.</summary>
internal enum AssetStatus : byte
{
    Active = 1,
    Disposed = 2,
}
