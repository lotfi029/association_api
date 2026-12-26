namespace Finance.Domain.Enums;

/// <summary>«المصدر»: which module a money document came from. Set once by the <c>FinancialTransaction</c> factory that makes
/// the document; a reversal takes its original's. Stored as a number, and the migration that filled the old documents wrote
/// these values as literals: never renumber them.</summary>
internal enum TransactionSource : byte
{
    /// <summary>A vendor receipt or purchase return of the store.</summary>
    Inventory = 1,

    /// <summary>A kitchen «تكلفة أخرى», or a vendor receipt or purchase return of the kitchen (its purchase order or its
    /// warehouse says so, never the fund).</summary>
    Kitchen = 2,

    /// <summary>An expense made from family needs (<c>fin.TransactionNeeds</c>).</summary>
    Needs = 3,

    /// <summary>A sponsor payment or a sponsorship cash order.</summary>
    Sponsorships = 4,

    /// <summary>A loan payout or collection.</summary>
    Loans = 5,

    /// <summary>Entered in Finance itself: a typed document, a transfer, a count or bank difference, a party move, an entry
    /// settlement.</summary>
    Manual = 6,
}
