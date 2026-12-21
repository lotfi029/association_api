using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Needs;

/// <summary>NWF N3: an expense linked to a need through <c>fin.TransactionNeeds</c>.</summary>
internal sealed record NeedExpenseLink(Guid NeedId, Guid TransactionId, string Number, TransactionStatus Status, bool Reversed);

/// <summary>NWF N3: the reads over <c>fin.TransactionNeeds</c>. Org-wide on purpose: whether a need already has an expense is
/// a fact about the need, not about the caller's funds (an expense in another fund still blocks a second one); only ids,
/// numbers and states leave here, never an amount.</summary>
internal static class NeedExpenseLinks
{
#pragma warning disable AMS0002 // NWF N3: the need → expense links, org-wide by design (a need's live expense in any fund blocks a second; the press and the readers return numbers and states only, no amount).
    public static async Task<List<NeedExpenseLink>> ForNeedsAsync(FinanceDbContext db, IReadOnlyCollection<Guid> needIds, CancellationToken ct)
    {
        if (needIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. needIds];
        return await db.TransactionNeeds.AsNoTracking()
            .Where(n => ids.Contains(n.NeedId))
            .Join(db.FinancialTransactions.AsNoTracking(), n => n.TransactionId, t => t.Id,
                (n, t) => new NeedExpenseLink(n.NeedId, t.Id, t.Number, t.Status, t.ReversedByTransactionId != null))
            .ToListAsync(ct);
    }
#pragma warning restore AMS0002

    /// <summary>A link that still holds the need: neither cancelled nor rejected (a Draft, a pending or a posted expense).</summary>
    public static bool IsLive(NeedExpenseLink link) => link.Status is not (TransactionStatus.Cancelled or TransactionStatus.Rejected);

    /// <summary>A Draft (or a pre-NOAPP pending) expense: the need reads «بانتظار الإكمال».</summary>
    public static bool IsDraft(NeedExpenseLink link) => link.Status is TransactionStatus.Draft or TransactionStatus.PendingApproval;
}
