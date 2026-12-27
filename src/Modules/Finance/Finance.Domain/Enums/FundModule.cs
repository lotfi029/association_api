namespace Finance.Domain.Enums;

/// <summary>«القسم الذي يخدمه الصندوق»: the module whose money a fund holds. Not the fund's <see cref="FundKind"/>, which is a
/// closed list copied onto every document; this is a setting. Stored as a number, and the migration that filled the kitchen's and
/// the loans' funds wrote these values as literals: never renumber them.</summary>
internal enum FundModule : byte
{
    Inventory = 1,
    Kitchen = 2,
    Needs = 3,
    Sponsorships = 4,
    Loans = 5,
}
