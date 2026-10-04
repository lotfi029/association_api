namespace Finance.Domain.Enums;

/// <summary>Rev. 2 table 12: how an asset entered the register.</summary>
internal enum AssetSource : byte
{
    Purchase = 1,
    InKind = 2,
    Opening = 3,
}
