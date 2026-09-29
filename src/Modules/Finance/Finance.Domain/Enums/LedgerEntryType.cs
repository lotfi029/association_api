namespace Finance.Domain.Enums;

/// <summary>The kind of one signed money-ledger row (plan §1, table 7).</summary>
internal enum LedgerEntryType : byte
{
    Opening = 1,
    Income = 2,
    Expense = 3,
    TransferOut = 4,
    TransferIn = 5,
    AdjustmentIn = 6,
    AdjustmentOut = 7,
    ReversalIn = 8,
    ReversalOut = 9,
}
