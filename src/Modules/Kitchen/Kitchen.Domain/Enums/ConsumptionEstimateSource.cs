namespace Kitchen.Domain.Enums;

/// <summary>FIX-2 (B3): where the unit value frozen on an unvalued consumption row at produce came from (E4). A valued row
/// (the batch has a unit value) has none (null = actual).</summary>
internal enum ConsumptionEstimateSource : byte
{
    Catalogue = 1,
    LastReceipt = 2,

    /// <summary>No estimate existed at produce («بلا سعر») - <c>EstimatedUnitValue</c> is null.</summary>
    None = 3,
}
