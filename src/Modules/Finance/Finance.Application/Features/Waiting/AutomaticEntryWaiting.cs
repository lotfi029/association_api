using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Finance.Application.Features.Waiting;

/// <summary>Kind 31: the documents another module made (a receipt, a kitchen cost, a sponsorship) that are to be completed, posted or
/// reviewed: those of the filter «تحتاج إجراء».</summary>
internal sealed class AutomaticEntryWaiting(FinanceDbContext db) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [FinanceKinds.AutomaticEntry];

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        var documents = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(EveryFund.Instance)
            .Where(t => t.IsSystemGenerated).Where(TransactionWaiting.NeedsAction)
            .Select(t => new { t.Id, t.Number, t.FundId }).ToListAsync(ct);
        return
        [
            .. documents.Select(t => new WaitingRecord(FinanceKinds.AutomaticEntry, t.Id, t.Number, [FinancePermissions.Transactions.Submit]) { FundId = t.FundId }),
        ];
    }
}
