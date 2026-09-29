namespace Finance.Domain.Enums;

/// <summary>D-FIN-15 presets: Weekly (Week×1), Monthly (Month×1), Quarterly (Month×3), SemiAnnual (Month×6),
/// Yearly (Year×1), Custom (any unit × N).</summary>
internal enum SponsorshipPreset : byte
{
    Weekly = 1,
    Monthly = 2,
    Quarterly = 3,
    SemiAnnual = 4,
    Yearly = 5,
    Custom = 6,
}
