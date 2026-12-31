using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Infrastructure;
using Finance.Infrastructure.Endpoints;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Drafts;

namespace Finance.Application.Features.Waiting;

/// <summary>The drafts of kind 39 in the accounts: transactions, loans, and counts of a box or checks of a bank account.</summary>
internal sealed class FinanceDrafts(FinanceDbContext db) : IDraftSource
{
#pragma warning disable AMS0002 // each draft is told to its maker alone, while they reach its fund (UnfinishedDraft)
    public async Task<IReadOnlyList<UnfinishedDraft>> GetAsync(DateTime madeBeforeUtc, CancellationToken ct = default)
    {
        var transactions = await db.FinancialTransactions.AsNoTracking()
            .Where(t => t.Status == TransactionStatus.Draft && !t.IsSystemGenerated && t.CreatedBy != null && t.CreatedAtUtc < madeBeforeUtc)
            .Select(t => new { t.Id, t.Type, t.FundId, MadeBy = t.CreatedBy!.Value })
            .ToListAsync(ct);
        var loans = await db.Loans.AsNoTracking()
            .Where(l => l.Status == LoanStatus.Draft && l.CreatedAtUtc < madeBeforeUtc)
            .Select(l => new { l.Id, l.FundId, l.CreatedBy })
            .ToListAsync(ct);
        var counts = await db.Reconciliations.AsNoTracking()
            .Where(r => r.Status == ReconciliationStatus.Draft && r.CreatedAtUtc < madeBeforeUtc)
            .Select(r => new { r.Id, r.Kind, r.PreparedBy })
            .ToListAsync(ct);

        return
        [
            .. transactions.Select(t => new UnfinishedDraft(
                t.Id, FinanceEnumLabels.Ar<TransactionType>(t.Type.ToString())!, t.MadeBy, [FinancePermissions.Transactions.Submit]) { FundId = t.FundId }),
            .. loans.Select(l => new UnfinishedDraft(l.Id, "قرض حسن", l.CreatedBy, [FinancePermissions.Loans.Manage]) { FundId = l.FundId }),
            .. counts.Select(r => new UnfinishedDraft(
                r.Id, FinanceEnumLabels.Ar<ReconciliationKind>(r.Kind.ToString())!, r.PreparedBy, [FinancePermissions.Reconciliation.Prepare]) { AllFunds = true }),
        ];
    }
#pragma warning restore AMS0002
}
