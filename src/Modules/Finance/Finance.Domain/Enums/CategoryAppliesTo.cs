namespace Finance.Domain.Enums;

/// <summary>Which funds a category may be used on (plan §2 Submit: "category direction and AppliesTo match the fund").</summary>
internal enum CategoryAppliesTo : byte
{
    AnyFund = 0,
    General = 1,
    Kitchen = 2,
}
