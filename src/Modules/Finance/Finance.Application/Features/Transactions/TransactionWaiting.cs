using System.Linq.Expressions;
using Finance.Domain.Enums;
using Finance.Domain.Transactions;

namespace Finance.Application.Features.Transactions;

/// <summary>Which documents wait for someone, in one place: the filter «تحتاج إجراء» and the notification of the automatic ones.</summary>
internal static class TransactionWaiting
{
    /// <summary>FRD-A2: still waiting (a Draft, or a PendingApproval left from before NOAPP, which can still be posted), or flagged for review
    /// and not closed (the dashboard's review count).</summary>
    public static readonly Expression<Func<FinancialTransaction, bool>> NeedsAction = t =>
        t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval
        || t.NeedsReview && t.Status != TransactionStatus.Rejected && t.Status != TransactionStatus.Cancelled;
}
