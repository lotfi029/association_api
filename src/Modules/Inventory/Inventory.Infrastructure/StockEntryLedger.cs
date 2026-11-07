using Inventory.Domain.Enums;

namespace Inventory.Infrastructure;

/// <summary>INV2-S4: the ledger name of a stock entry or count, and the old status words the cross-module contracts carry
/// (P1: a contract keeps its shape - a submitted receipt still reads "Confirmed" to Kitchen and Finance).</summary>
internal static class StockEntryLedger
{
    public const string SourceDocumentType = "StockEntry";
    public const string CountSourceDocumentType = "StockCount";

    public static string LegacyReceiptStatus(StockEntryStatus status) => status switch
    {
        StockEntryStatus.Draft => "Draft",
        StockEntryStatus.Submitted => "Confirmed",
        StockEntryStatus.InTransit => "Dispatched",
        _ => "Cancelled",
    };

    public static string LegacyTransferStatus(StockEntryStatus status) => status switch
    {
        StockEntryStatus.Draft => "Draft",
        StockEntryStatus.InTransit => "Dispatched",
        StockEntryStatus.Submitted => "Received",
        _ => "Cancelled",
    };
}
