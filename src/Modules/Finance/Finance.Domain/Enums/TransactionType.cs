namespace Finance.Domain.Enums;

/// <summary>One table for every money document (plan §1, table 5).</summary>
internal enum TransactionType : byte
{
    Income = 1,
    Expense = 2,
    Transfer = 3,
    Adjustment = 4,
    Reversal = 5,

    /// <summary>«تحويل بين الصناديق»: money of one fund becomes another's, inside one account. Never income or expense.</summary>
    FundTransfer = 6,
}
