using System.Data;
using BuildingBlocks;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Domain.Enums;
using Finance.Domain.Transactions;
using Finance.Infrastructure.Ledger;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Finance.Infrastructure;

/// <summary>association_docs#138: see <see cref="IFundCheckReader"/>. The balance is the shared sum (<see cref="FundBalances"/>).</summary>
internal sealed class FundCheckReader(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser) : IFundCheckReader
{
#pragma warning disable AMS0002 // org-wide by design: «enough» is told to whoever may read the record. The figures leave only for a fund in the caller's scope (MaySeeFigures).
    public async Task<IReadOnlyList<FundCheck>> CheckAsync(IReadOnlyCollection<FundCheckRequest> requests, CancellationToken ct = default)
    {
        if (requests.Count == 0)
        {
            return [];
        }

        // One moment for every sum below: an expense that the outbox makes, or someone posts, between two of them would be taken
        // off as the record's own without being in what waits (or the reverse). A caller's own transaction keeps its isolation.
        await using IDbContextTransaction? snapshot = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct)
            : null;

        Guid[] ids = [.. requests.Select(r => r.FundId).Distinct()];
        var funds = await db.Funds.AsNoTracking().Where(f => ids.Contains(f.Id))
            .Select(f => new { f.Id, f.NameAr, f.IsActive }).ToDictionaryAsync(f => f.Id, ct);
        Dictionary<Guid, decimal> balances = await FundBalances.TotalsAsync(db.MoneyLedger.AsNoTracking().Where(e => ids.Contains(e.FundId)), ct);

        // Money that waits to leave the fund, by the same sums the funds list shows.
        IQueryable<FinancialTransaction> documents = db.FinancialTransactions.AsNoTracking().Where(t => t.IsActive);
        Dictionary<Guid, FundWaitingSum> waiting = await FundWaiting.SumsAsync(documents, ids, ct);
        Dictionary<(Guid Source, Guid Fund), decimal> own = await OwnAsync(
            FundWaiting.On(documents, ids).Where(t => t.Type == TransactionType.Expense),
            [.. requests.Where(r => r.SourceId is not null).Select(r => r.SourceId!.Value).Distinct()], ct);

        List<FundCheck> checks = [];
        foreach (FundCheckRequest request in requests)
        {
            if (!funds.TryGetValue(request.FundId, out var fund))
            {
                continue;
            }

            decimal balance = balances.GetValueOrDefault(fund.Id);
            decimal waits = (waiting.GetValueOrDefault(fund.Id)?.Out ?? 0)
                - (request.SourceId is Guid source ? own.GetValueOrDefault((source, fund.Id)) : 0);
            decimal missing = Math.Max(0, request.Amount - (balance - waits));
            bool figures = MaySeeFigures(fund.Id);
            checks.Add(new FundCheck(
                fund.Id, fund.NameAr, fund.IsActive, figures ? balance : null, figures ? waits : null, figures ? missing : null, missing == 0));
        }

        return checks;
    }
#pragma warning restore AMS0002

    /// <summary>What the waiting expenses already hold for each source: a sponsorship order's whole document, but only the need's
    /// own part of an expense made for several needs.</summary>
#pragma warning disable AMS0002 // org-wide by design, as the sum it is taken from: only the named sources' own parts, never returned as a figure.
    private async Task<Dictionary<(Guid Source, Guid Fund), decimal>> OwnAsync(
        IQueryable<FinancialTransaction> expenses, Guid[] sources, CancellationToken ct)
    {
        if (sources.Length == 0)
        {
            return [];
        }

        var orders = await expenses.Where(t => t.SourceSponsorshipDocumentId != null && sources.Contains(t.SourceSponsorshipDocumentId.Value))
            .Select(t => new { Source = t.SourceSponsorshipDocumentId!.Value, t.FundId, t.Amount }).ToListAsync(ct);
        var needs = await db.TransactionNeeds.AsNoTracking().Where(n => sources.Contains(n.NeedId))
            .Join(expenses, n => n.TransactionId, t => t.Id, (n, t) => new { Source = n.NeedId, t.FundId, n.Amount }).ToListAsync(ct);
        return orders.Concat(needs).GroupBy(x => (x.Source, x.FundId)).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
    }
#pragma warning restore AMS0002

    /// <summary>The one decision about who sees a fund's money from another module.</summary>
    private bool MaySeeFigures(Guid fundId) =>
        currentUser.HasPermission(FinancePermissions.Transactions.View) && fundContext.CanAccess(fundId);
}
