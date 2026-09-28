namespace Kitchen.Domain.Enums;

/// <summary>MC-A1 (M2): packaging and bread are per meal (one serving); gas is per recipe batch.</summary>
internal enum CostExtraBasis : byte
{
    PerMeal = 1,
    PerBatch = 2,
}
