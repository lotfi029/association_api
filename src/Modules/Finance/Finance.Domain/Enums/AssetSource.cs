namespace Finance.Domain.Enums;

/// <summary>Rev. 2 table 12: how an asset entered the register.
/// RAP (2026-12): retired with fixed assets. Every value stays - stored as a number, a removed value would make old rows
/// unreadable.</summary>
internal enum AssetSource : byte
{
    Purchase = 1,
    InKind = 2,
    Opening = 3,
}
