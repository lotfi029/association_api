using Finance.Contracts.Funds;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure;

/// <summary>KD-6 / D14: what production reads of Finance (see <see cref="IKitchenFundReader"/>). Only the named
/// documents - no fund, account or ledger row leaves Finance.</summary>
internal sealed class KitchenFundReader(FinanceDbContext db) : IKitchenFundReader
{
#pragma warning disable AMS0002 // KD-6: org-wide by design - the named documents, read for the kitchen module (gated Kitchen.Costing.View there)
    public async Task<IReadOnlyList<KitchenExpenseRef>> GetByReceiptsAsync(IReadOnlyCollection<Guid> receiptIds, CancellationToken ct = default)
    {
        if (receiptIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. receiptIds.Distinct()];
        var rows = await db.FinancialTransactions.AsNoTracking()
            .Where(t => t.SourceReceiptId != null && ids.Contains(t.SourceReceiptId.Value)
                && t.Type == TransactionType.Expense)
            .Select(t => new { t.Id, t.Number, Receipt = t.SourceReceiptId!.Value, t.Status, t.Amount, t.NeedsReview, t.ReversedByTransactionId, t.CreatedAtUtc, t.ApprovedAtUtc })
            .ToListAsync(ct);
        Guid[] reversals = [.. rows.Where(r => r.ReversedByTransactionId != null).Select(r => r.ReversedByTransactionId!.Value)];
        HashSet<Guid> approvedReversals = reversals.Length == 0 ? [] : [.. await db.FinancialTransactions.AsNoTracking()
            .Where(r => reversals.Contains(r.Id) && r.Status == TransactionStatus.Approved).Select(r => r.Id).ToListAsync(ct)];
        return [.. rows.OrderBy(r => r.CreatedAtUtc).ThenBy(r => r.Number).Select(r => new KitchenExpenseRef(
            r.Id, r.Number, r.Receipt, r.Status.ToString(), r.Amount, r.NeedsReview,
            r.ReversedByTransactionId is { } rv && approvedReversals.Contains(rv), r.CreatedAtUtc, r.ApprovedAtUtc))];
    }

    public async Task<IReadOnlyList<KitchenCostExpenseRef>> GetCostExpensesAsync(IReadOnlyCollection<Guid> expenseIds, CancellationToken ct = default)
    {
        if (expenseIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. expenseIds.Distinct()];
        var rows = await db.FinancialTransactions.AsNoTracking()
            .Where(t => ids.Contains(t.Id) && t.SourceKitchenCostId != null)
            .Select(t => new { t.Id, t.Number, t.Status, t.Amount, t.NeedsReview, t.ReversedByTransactionId, t.ApprovedAtUtc })
            .ToListAsync(ct);
        return [.. rows.Select(r => new KitchenCostExpenseRef(
            r.Id, r.Number, r.Status.ToString(), r.Amount, r.NeedsReview, r.ReversedByTransactionId is not null, r.ApprovedAtUtc))];
    }
#pragma warning restore AMS0002
}
