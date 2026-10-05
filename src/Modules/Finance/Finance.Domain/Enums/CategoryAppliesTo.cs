namespace Finance.Domain.Enums;

/// <summary>Which funds a category may be used on (plan §2 Submit: "category direction and AppliesTo match the fund"). Rev. 2 (A2): <see cref="Loan"/> fits only the loan fund; <see cref="AnyFund"/> still fits it.</summary>
internal enum CategoryAppliesTo : byte
{
    AnyFund = 0,
    General = 1,
    Kitchen = 2,
    Loan = 3,
}
