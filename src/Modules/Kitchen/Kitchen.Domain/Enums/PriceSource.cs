namespace Kitchen.Domain.Enums;

/// <summary>MC (§3.2): where a unit price came from - يدوي (the kitchen price list), تقديري (the E4 estimate:
/// catalogue, then last receipt) or بلا سعر.</summary>
internal enum PriceSource : byte
{
    Manual = 1,
    Estimated = 2,
    None = 3,
}
