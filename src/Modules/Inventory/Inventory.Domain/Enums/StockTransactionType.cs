namespace Inventory.Domain.Enums;

/// <summary>FR-TRX-001. The one ledger's movement classification - distinct from
/// StockTransaction.SourceDocumentType, which names the originating document table as a plain
/// string, not this enum.</summary>
internal enum StockTransactionType : byte
{
    Receipt = 1,
    Distribution = 2,
    Transfer = 3,
    Adjustment = 4,
    Return = 5,
    Reversal = 6,
}
