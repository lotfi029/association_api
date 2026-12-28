namespace Finance.Contracts.Funds;

/// <summary>PO-6S (G2/G3): what Inventory may show about a purchase order's money - the Finance documents made from it
/// (receipt expenses and purchase-return incomes, by <c>SourcePurchaseOrderId</c>). Org-wide by design: one order's
/// documents; Inventory gates the read with <c>Finance.Transactions.View</c>. The fund's balance is <see cref="IFundCheckReader"/>'s.</summary>
public interface IPurchaseOrderMoneyReader
{
    Task<IReadOnlyList<PurchaseOrderMoneyDocument>> GetDocumentsAsync(Guid purchaseOrderId, CancellationToken ct = default);
}

/// <summary>Type is <c>Expense</c> (a receipt) or <c>Income</c> (a purchase return); Status is the Finance status name;
/// <see cref="Reversed"/> = an approved reversal exists.</summary>
public sealed record PurchaseOrderMoneyDocument(
    Guid Id, string Number, string Type, string Status, decimal Amount, bool NeedsReview, bool Reversed, Guid? SourceReceiptId,
    DateOnly Date, DateTime CreatedAtUtc);
