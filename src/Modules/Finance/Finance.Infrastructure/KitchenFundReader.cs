using Finance.Contracts.Funds;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure;

/// <summary>KD-6 / D14: a fund for production (see <see cref="IKitchenFundReader"/>). Reads only the named fund
/// and its documents - no other fund, account or ledger row leaves Finance.</summary>
internal sealed class KitchenFundReader(FinanceDbContext db) : IKitchenFundReader
{
#pragma warning disable AMS0002 // KD-6: org-wide by design - one fund's spending, read for the kitchen module (gated Kitchen.Costing.View there)
    public async Task<IReadOnlyList<KitchenSpendDay>> GetSpendAsync(Guid fundId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        string[] materials = [TransactionCategory.SystemCodes.KitchenPurchases, TransactionCategory.SystemCodes.StorePurchases];
        List<Guid> materialCategories = await db.TransactionCategories.AsNoTracking()
            .Where(c => materials.Contains(c.Code!)).Select(c => c.Id).ToListAsync(ct);

        var expenses = await db.FinancialTransactions.AsNoTracking()
            .Where(t => t.FundId == fundId && t.Type == TransactionType.Expense && t.Status == TransactionStatus.Approved
                && t.Date >= from && t.Date <= to)
            .Select(t => new { t.Date, t.Amount, t.SourceReceiptId, t.SourceKitchenCostId, t.CategoryId })
            .ToListAsync(ct);
        var reversals = await db.FinancialTransactions.AsNoTracking()
            .Where(r => r.Type == TransactionType.Reversal && r.Status == TransactionStatus.Approved && r.Date >= from && r.Date <= to
                && r.ReversesTransactionId != null)
            .Join(db.FinancialTransactions.AsNoTracking().Where(t => t.FundId == fundId && t.Type == TransactionType.Expense),
                r => r.ReversesTransactionId, t => t.Id,
                (r, t) => new { r.Date, Amount = -r.Amount, t.SourceReceiptId, t.SourceKitchenCostId, t.CategoryId })
            .ToListAsync(ct);

        string KindOf(Guid? receipt, Guid? cost, Guid? category) =>
            cost is not null ? "OtherCost"
            : receipt is not null || category is { } c && materialCategories.Contains(c) ? "Materials"
            : "Other";

        return [.. expenses.Concat(reversals)
            .GroupBy(x => (x.Date, Kind: KindOf(x.SourceReceiptId, x.SourceKitchenCostId, x.CategoryId), x.SourceKitchenCostId))
            .Select(g => new KitchenSpendDay(g.Key.Date, g.Key.Kind, g.Key.SourceKitchenCostId, g.Sum(x => x.Amount)))
            .OrderBy(d => d.Date).ThenBy(d => d.Kind)];
    }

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
