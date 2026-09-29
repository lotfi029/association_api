namespace Finance.Domain.Enums;

/// <summary>A cash box or a bank account (plan §1, table 3).</summary>
internal enum AccountType : byte
{
    Cash = 1,
    Bank = 2,
}
