using BuildingBlocks;
using BuildingBlocks.Discovery;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Endpoints;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Discovery;

/// <summary>DA-2: Finance's groups — sponsorships by number (<c>Finance.Sponsorships.View</c>) and financial documents by
/// number (<c>Finance.Transactions.View</c>), each only in the caller's funds (<c>ApplyFundScope</c>). The type word is
/// <see cref="FinanceEnumLabels"/>' (the twin of association_web <c>enum-labels.ts</c>).</summary>
internal sealed class FinanceSearchSource(FinanceDbContext db, ICurrentUser currentUser, IFundContext fundContext) : IGlobalSearchSource
{
    public async Task<IReadOnlyList<SearchGroup>> SearchAsync(string text, int take, CancellationToken ct = default)
    {
        string pattern = LikePattern.Contains(text)!;
        var groups = new List<SearchGroup>();

        if (currentUser.HasPermission(FinancePermissions.Sponsorships.View))
        {
            List<SearchHit> sponsorships = await db.Sponsorships.ApplyFundScope(fundContext)
                .Where(s => EF.Functions.ILike(s.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(s => s.CreatedAtUtc).Take(take)
                .Select(s => new SearchHit(s.Id, s.Number, "كفالة", "sponsorship"))
                .ToListAsync(ct);
            if (sponsorships.Count > 0)
            {
                groups.Add(new SearchGroup("sponsorships", "الكفالات", sponsorships));
            }
        }

        if (currentUser.HasPermission(FinancePermissions.Transactions.View))
        {
            var transactions = await db.FinancialTransactions.ApplyFundScope(fundContext)
                .Where(t => EF.Functions.ILike(t.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(t => t.CreatedAtUtc).Take(take)
                .Select(t => new { t.Id, t.Number, t.Type })
                .ToListAsync(ct);
            if (transactions.Count > 0)
            {
                groups.Add(new SearchGroup("documents", "المستندات", transactions
                    .Select(t => new SearchHit(t.Id, t.Number, FinanceEnumLabels.Ar<TransactionType>(t.Type.ToString()), "transaction"))
                    .ToList()));
            }
        }

        return groups;
    }
}

/// <summary>DA-3: Finance's activity — financial document status changes (<c>TransactionStatusHistory</c>, insert-only),
/// only with <c>Finance.Transactions.View</c> and only for documents of the caller's funds.</summary>
internal sealed class FinanceActivitySource(FinanceDbContext db, ICurrentUser currentUser, IFundContext fundContext) : IRecentActivitySource
{
    public async Task<IReadOnlyList<ActivityEntry>> RecentAsync(int take, CancellationToken ct = default)
    {
        if (!currentUser.HasPermission(FinancePermissions.Transactions.View))
        {
            return [];
        }

        var rows = await db.TransactionStatusHistory
            .Join(db.FinancialTransactions.ApplyFundScope(fundContext), h => h.TransactionId, t => t.Id,
                (h, t) => new { h.AtUtc, h.EmployeeId, h.ToStatus, t.Id, t.Number, t.Type })
            .OrderByDescending(x => x.AtUtc).Take(take)
            .ToListAsync(ct);

        return rows.Select(r => new ActivityEntry(
                r.AtUtc, r.EmployeeId,
                $"{FinanceEnumLabels.Ar<TransactionType>(r.Type.ToString())} {r.Number}: {FinanceEnumLabels.Ar<TransactionStatus>(r.ToStatus.ToString())}",
                $"/finance/transactions?tab=register&open={r.Id}"))
            .ToList();
    }
}
