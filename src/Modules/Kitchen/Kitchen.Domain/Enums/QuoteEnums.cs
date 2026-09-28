namespace Kitchen.Domain.Enums;

/// <summary>MC-A2 (M5): what the donor gives - money, the ingredients themselves, or a mix (per-line ticks).</summary>
internal enum QuoteMode : byte
{
    Money = 1,
    Ingredients = 2,
    Mixed = 3,
}

/// <summary>MC-A2 (M5). <see cref="Expired"/> is never stored: a Draft or Sent quote whose <c>ValidUntil</c> has passed
/// reads as Expired (computed on read - no job).</summary>
internal enum QuoteStatus : byte
{
    Draft = 1,
    Sent = 2,
    Accepted = 3,
    Converted = 4,
    Declined = 5,
    Expired = 6,
}

/// <summary>MC-A2 (M6): an ingredient line or an extra (packaging, gas…).</summary>
internal enum QuoteLineKind : byte
{
    Ingredient = 1,
    Extra = 2,
}
