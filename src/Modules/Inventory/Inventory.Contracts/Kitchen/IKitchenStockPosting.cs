using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Contracts.Kitchen;

/// <summary>
/// KV2 ADR-KV2-1: the ONE synchronous cross-module write - kitchen stock lives only in the Inventory V3 ledger, and a kitchen
/// command posts it in its own transaction. Every write method takes the kitchen's <see cref="DbContext"/> (its open
/// connection and current transaction are shared); the implementation calls only <c>DocumentPosting</c> /
/// <c>StockPoster</c>, so Inventory's validation, moving average, ledger trigger and outbox run unchanged. Quantities are
/// stock units. Every document carries <see cref="KitchenDocRef"/> (line and external reference).
/// </summary>
public interface IKitchenStockPosting
{
    /// <summary>The one system kitchen store (<c>Warehouses.IsKitchenStore</c>), or null before it is seeded.</summary>
    Task<KitchenStoreInfo?> GetStoreAsync(CancellationToken ct = default);

    /// <summary>KL-A6 (Q12): the hidden kitchen store's last step - its open purchase orders are pointed at
    /// <paramref name="targetWarehouseId"/> and the store is deactivated. Run after its stock was moved out; returns the
    /// number of orders moved.</summary>
    Task<Result<int>> RetireStoreAsync(DbContext caller, Guid storeWarehouseId, Guid targetWarehouseId, CancellationToken ct = default);

    /// <summary>SU-2: an ST Draft from <paramref name="fromWarehouseId"/> into the kitchen store; Inventory dispatches it.</summary>
    Task<Result<KitchenPostedDoc>> CreateTransferRequestAsync(
        DbContext caller, Guid fromWarehouseId, Guid storeWarehouseId, IReadOnlyList<KitchenStockLine> lines, KitchenDocRef reference, CancellationToken ct = default);

    /// <summary>D6: a line's approval - an ST from <paramref name="fromWarehouseId"/> into the kitchen store, submitted at once
    /// (the store takes no receiving step).</summary>
    Task<Result<KitchenPostedDoc>> PostTransferInAsync(
        DbContext caller, Guid fromWarehouseId, Guid storeWarehouseId, IReadOnlyList<KitchenStockLine> lines, KitchenDocRef reference, CancellationToken ct = default);

    /// <summary>The kitchen receives an InTransit ST into its store; a shortfall needs a reason (V3 two-step receive).</summary>
    Task<Result<KitchenPostedDoc>> ReceiveTransferAsync(
        DbContext caller, Guid documentId, IReadOnlyList<KitchenReceiveLine>? received, string? shortfallReason, CancellationToken ct = default);

    /// <summary>PR-3: an SI Submitted from the store, IssueTo = Kitchen, reason «استهلاك إنتاج»; each line's V3 rate comes back.</summary>
    Task<Result<KitchenPostedDoc>> PostConsumptionAsync(
        DbContext caller, Guid storeWarehouseId, IReadOnlyList<KitchenStockLine> lines, KitchenDocRef reference, CancellationToken ct = default);

    /// <summary>Run waste, write-off, close-out: an SA Submitted on the store (counted = system − qty).</summary>
    Task<Result<KitchenPostedDoc>> PostWasteAsync(
        DbContext caller, Guid storeWarehouseId, IReadOnlyList<KitchenStockLine> lines, string reason, KitchenDocRef reference, CancellationToken ct = default);

    /// <summary>KM-2: an ST from the store back to a main warehouse - dispatched when the target requires receiving, else
    /// submitted.</summary>
    Task<Result<KitchenPostedDoc>> PostReturnAsync(
        DbContext caller, Guid storeWarehouseId, Guid toWarehouseId, IReadOnlyList<KitchenStockLine> lines, KitchenDocRef reference, CancellationToken ct = default);

    /// <summary>D8 preview: what cancelling these documents would need back from the store that isn't there.</summary>
    Task<IReadOnlyList<KitchenCancelBlocker>> PreviewCancelAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken ct = default);

    /// <summary>D8 / cancel: a V3 cancel (exact reversal at the original rates); a Draft ST is soft-deleted instead.</summary>
    Task<Result> CancelAsync(DbContext caller, Guid documentId, string reason, CancellationToken ct = default);

    /// <summary>The kitchen documents (header + status + lines) by id - the line card, the transfer receive screen.</summary>
    Task<IReadOnlyList<KitchenDocInfo>> GetDocumentsAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken ct = default);

    /// <summary>KV2-K6 (SU-5): the purchase receipts (PR, Submitted or Cancelled) against one PO - the kitchen records what a
    /// line's purchase brought in from them, document by document.</summary>
    Task<IReadOnlyList<KitchenDocInfo>> GetPurchaseReceiptsAsync(Guid purchaseOrderId, CancellationToken ct = default);

    /// <summary>KD-4: the kitchen receives a sent purchase order into its store - one PR (Purchase, the PO's supplier), the
    /// quantity and the real unit price per PO line, submitted at once (Inventory publishes <c>PurchaseOrderReceived</c> and
    /// <c>VendorReceiptConfirmed</c>). The optional file is the receipt's Proof attachment (magic bytes checked).</summary>
    Task<Result<KitchenPostedDoc>> ReceivePurchaseAsync(
        DbContext caller, Guid purchaseOrderId, IReadOnlyList<KitchenPurchaseReceiveLine> lines, string? notes,
        KitchenAttachmentInput? attachment, CancellationToken ct = default);

    /// <summary>Store balances (stock units, value, moving-average rate); all items when <paramref name="itemIds"/> is null.</summary>
    Task<IReadOnlyList<KitchenStoreBalance>> GetStoreBalancesAsync(Guid storeWarehouseId, IReadOnlyCollection<Guid>? itemIds, CancellationToken ct = default);

    /// <summary>Balances of the given items in the given (main) warehouses - the supply split's second source (SU-1).</summary>
    Task<IReadOnlyList<KitchenWarehouseBalance>> GetWarehouseBalancesAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct = default);

    /// <summary>KD-8: the rate per item = the kitchen store's own V3 moving-average rate (its last one while the balance is 0);
    /// an item the store never held has none. Never another warehouse's rate.</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> GetRatesAsync(Guid storeWarehouseId, IReadOnlyCollection<Guid> itemIds, CancellationToken ct = default);

    /// <summary>Stock-unit facts per item: name, stock unit and whether it allows fractions; templates map to their variants.</summary>
    Task<IReadOnlyList<KitchenItemRef>> GetItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct = default);

    /// <summary>A unit's factor to the item's stock unit (1 for the stock unit itself); null = no conversion.</summary>
    Task<decimal?> GetConversionFactorAsync(Guid itemId, Guid uomId, CancellationToken ct = default);

    /// <summary>Ready meals as stock: the meal's stock item - <paramref name="existingItemId"/> when it still exists, else a new
    /// plain item named after the meal (unit «حصة», whole numbers; group «وجبات جاهزة»), both created on first use.</summary>
    Task<Guid> EnsureMealItemAsync(DbContext caller, string mealNameAr, Guid? existingItemId, CancellationToken ct = default);

    /// <summary>Ready meals moved into an active ordinary warehouse: an SA increase valued at <paramref name="rate"/> (the meal's
    /// cost per serving; null = the current rate).</summary>
    Task<Result<KitchenPostedDoc>> PostMealsInAsync(
        DbContext caller, Guid warehouseId, Guid itemId, decimal qty, decimal? rate, KitchenDocRef reference, CancellationToken ct = default);

    /// <summary>Ready meals taken back from a warehouse to production: an SA decrease, refused when the warehouse holds too few.</summary>
    Task<Result<KitchenPostedDoc>> PostMealsOutAsync(
        DbContext caller, Guid warehouseId, Guid itemId, decimal qty, KitchenDocRef reference, CancellationToken ct = default);
}

/// <summary>What a production document points back to: the line and the external reference (production without kitchens).</summary>
public sealed record KitchenDocRef(Guid? LineId, string ExternalRefType, Guid? ExternalRefId, string? ExternalRefNumber);

public sealed record KitchenStockLine(Guid ItemId, decimal Qty);

public sealed record KitchenReceiveLine(Guid DocumentLineId, decimal ReceivedQty);

/// <summary>KD-4: one PO line received - the quantity in the line's unit and the real price per that unit.</summary>
public sealed record KitchenPurchaseReceiveLine(Guid PurchaseOrderLineId, decimal Qty, decimal Rate, bool UpdatePrice = false);

public sealed record KitchenAttachmentInput(string FileName, byte[] Content);

public sealed record KitchenPostedDoc(Guid DocumentId, string Number, string Status, IReadOnlyList<KitchenPostedLine> Lines);

/// <summary>One posted line: quantity (stock units), the V3 valuation rate and value; <see cref="SentQty"/> for a transfer.</summary>
public sealed record KitchenPostedLine(Guid DocumentLineId, Guid ItemId, decimal Qty, decimal Rate, decimal Value, decimal? SentQty);

public sealed record KitchenStoreInfo(Guid WarehouseId, string Code, string NameAr, bool IsActive, bool RequireReceiving, Guid? FundId = null);

public sealed record KitchenStoreBalance(Guid ItemId, decimal Qty, decimal Rate, decimal Value);

public sealed record KitchenWarehouseBalance(Guid WarehouseId, string WarehouseNameAr, Guid ItemId, decimal Qty, decimal Rate);

public sealed record KitchenCancelBlocker(Guid DocumentId, string Number, Guid ItemId, decimal Needed, decimal Available);

public sealed record KitchenDocInfo(
    Guid DocumentId, string Number, string DocType, string Status, Guid? SourceWarehouseId, Guid? TargetWarehouseId, Guid? KitchenLineId,
    string? ExternalRefType, Guid? ExternalRefId, string? ShortfallReason, DateTime? SubmittedAtUtc, DateTime? ReceivedAtUtc,
    IReadOnlyList<KitchenPostedLine> Lines);

public sealed record KitchenItemRef(Guid ItemId, string Code, string NameAr, Guid StockUomId, bool AllowsFractions, bool IsTemplate, bool IsActive, string? StockUomNameAr = null);
