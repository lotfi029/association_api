using Finance.Contracts;
using Finance.Infrastructure;
using Finance.Infrastructure.Ledger;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Finance.Application.Features.Waiting;

/// <summary>Kind 33: the funds whose own money is below zero, by the balance of the funds page (<see cref="FundBalances"/>). One that may go
/// below zero is told too: only such a fund, or an undone payment, can get there.</summary>
internal sealed class FundBelowZeroWaiting(FinanceDbContext db) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [FinanceKinds.FundBelowZero];

#pragma warning disable AMS0002 // nobody is asking: each record is told only to who reaches its fund (WaitingRecord.FundId)
    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        Dictionary<Guid, decimal> balances = await FundBalances.TotalsAsync(db.MoneyLedger.AsNoTracking(), ct);
        Guid[] below = [.. balances.Where(b => b.Value < 0).Select(b => b.Key)];
        var funds = below.Length == 0 ? [] : await db.Funds.AsNoTracking().Where(f => below.Contains(f.Id)).Select(f => new { f.Id, f.NameAr }).ToListAsync(ct);
        return [.. funds.Select(f => new WaitingRecord(FinanceKinds.FundBelowZero, f.Id, f.NameAr, [FinancePermissions.Funds.Manage]) { FundId = f.Id })];
    }
#pragma warning restore AMS0002
}
