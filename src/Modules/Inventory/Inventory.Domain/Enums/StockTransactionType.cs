namespace Inventory.Domain.Enums;

/// <summary>FR-TRX-001. The one ledger's movement classification - distinct from
/// StockTransaction.SourceDocumentType, which names the originating document table as a plain
/// string, not this enum. Kitchen K1 (D-KIT-10/17): <see cref="KitchenIssue"/>/
/// <see cref="KitchenReturn"/> are the two new movement types a <c>KitchenIssue</c>/
/// <c>KitchenReturnReceipt</c> confirm writes - values 7/8, the first free values after N1's own
/// six (confirmed by reading this file directly, not assumed; the underlying column is
/// <c>smallint</c> with no CHECK constraint on its range).</summary>
internal enum StockTransactionType : byte
{
    Receipt = 1,
    Distribution = 2,
    Transfer = 3,
    Adjustment = 4,
    Return = 5,
    Reversal = 6,
    KitchenIssue = 7,
    KitchenReturn = 8,

    /// <summary>LR (D6): a unit handed over on a lending (−1), back from a lending (+1), retired from stock (−1).
    /// Appended, never renumbered.</summary>
    LendingOut = 9,
    LendingReturn = 10,
    Retirement = 11,
}
