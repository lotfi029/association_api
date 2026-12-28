using Finance.Contracts.Funds;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure;

/// <summary>PO-6S (G2/G3): see <see cref="IPurchaseOrderMoneyReader"/>. Reads only one order's documents.</summary>
internal sealed class PurchaseOrderMoneyReader(FinanceDbContext db) : IPurchaseOrderMoneyReader
{
#pragma warning disable AMS0002 // PO-6S: org-wide by design - one PO's documents for Inventory (gated Finance.Transactions.View there)
    public async Task<IReadOnlyList<PurchaseOrderMoneyDocument>> GetDocumentsAsync(Guid purchaseOrderId, CancellationToken ct = default)
    {
        var rows = await db.FinancialTransactions.AsNoTracking()
            .Where(t => t.SourcePurchaseOrderId == purchaseOrderId && (t.Type == TransactionType.Expense || t.Type == TransactionType.Income))
            .Select(t => new { t.Id, t.Number, t.Type, t.Status, t.Amount, t.NeedsReview, t.ReversedByTransactionId, t.SourceReceiptId, t.Date, t.CreatedAtUtc })
            .ToListAsync(ct);
        Guid[] reversals = [.. rows.Where(r => r.ReversedByTransactionId != null).Select(r => r.ReversedByTransactionId!.Value)];
        HashSet<Guid> approvedReversals = reversals.Length == 0 ? [] : [.. await db.FinancialTransactions.AsNoTracking()
            .Where(r => reversals.Contains(r.Id) && r.Status == TransactionStatus.Approved).Select(r => r.Id).ToListAsync(ct)];
        return [.. rows.OrderBy(r => r.CreatedAtUtc).ThenBy(r => r.Number).Select(r => new PurchaseOrderMoneyDocument(
            r.Id, r.Number, r.Type.ToString(), r.Status.ToString(), r.Amount, r.NeedsReview,
            r.ReversedByTransactionId is { } rv && approvedReversals.Contains(rv), r.SourceReceiptId, r.Date, r.CreatedAtUtc))];
    }
#pragma warning restore AMS0002
}
