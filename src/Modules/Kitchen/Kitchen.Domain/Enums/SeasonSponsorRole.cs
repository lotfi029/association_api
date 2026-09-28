namespace Kitchen.Domain.Enums;

/// <summary>SE-A1 (N2): what a declared season supporter backs (E5c).</summary>
internal enum SeasonSponsorRole : byte
{
    Main = 1,
    Meals = 2,
    InKind = 3,
    Cash = 4,
    Other = 5,
}
