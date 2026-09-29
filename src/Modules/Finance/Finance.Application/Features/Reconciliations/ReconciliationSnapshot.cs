using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Reconciliations;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Finance.Application.Features.Reconciliations;

/// <summary>The figures of one reconciliation, computed now.</summary>
internal sealed record ReconciliationFigures(decimal SystemBalance, decimal OutstandingIn, decimal OutstandingOut, decimal? Difference);

/// <summary>
/// The one place a reconciliation's figures are computed (plan §2): the detail's preview, submit's snapshot and approve's
/// O7 re-check all call <see cref="ComputeAsync"/>, so they cannot disagree.
/// <list type="bullet">
/// <item><b>System balance</b> = Σ the account's ledger rows dated on or before the as-of date.</item>
/// <item><b>Bank candidates</b> = the account's ledger rows dated on or before the as-of date that no OTHER reconciliation
/// has cleared (a cancelled one's items are deleted, O8), Opening rows excluded - the opening balance is by definition
/// what the bank already showed. <b>Outstanding in/out</b> = the candidates this reconciliation has not cleared
/// (deposits in transit / unpresented payments).</item>
/// <item><b>Difference</b>: cash = counted − system; bank = statement − (system − outstanding in + outstanding out). Null
/// until the count or the statement balance is entered.</item>
/// </list>
/// Reads the ledger through <c>ApplyFundScope</c>; the caller has already scope-checked the reconciliation.
/// </summary>
internal static class ReconciliationSnapshot
{
    public static IQueryable<Guid> ClearedElsewhere(FinanceDbContext db, Guid reconciliationId) =>
        db.ReconciliationItems.Where(i => i.ReconciliationId != reconciliationId).Select(i => i.LedgerEntryId);

    public static async Task<ReconciliationFigures> ComputeAsync(FinanceDbContext db, IFundContext fundContext, Reconciliation r, CancellationToken ct)
    {
        IQueryable<Domain.Transactions.MoneyLedgerEntry> rows = db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.AccountId == r.AccountId && e.Date <= r.AsOfDate);
        decimal system = await rows.SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

        if (r.Kind == ReconciliationKind.CashCount)
        {
            return new(system, 0m, 0m, r.CountedBalance is decimal counted ? counted - system : null);
        }

        IQueryable<Guid> elsewhere = ClearedElsewhere(db, r.Id);
        IQueryable<Guid> mine = db.ReconciliationItems.Where(i => i.ReconciliationId == r.Id).Select(i => i.LedgerEntryId);
        var outstanding = await rows
            .Where(e => e.EntryType != LedgerEntryType.Opening && !elsewhere.Contains(e.Id) && !mine.Contains(e.Id))
            .GroupBy(_ => 1)
            .Select(g => new
            {
                In = g.Sum(e => e.Amount > 0 ? e.Amount : 0m),
                Out = g.Sum(e => e.Amount < 0 ? -e.Amount : 0m),
            })
            .FirstOrDefaultAsync(ct);
        decimal outIn = outstanding?.In ?? 0m;
        decimal outOut = outstanding?.Out ?? 0m;
        return new(system, outIn, outOut, r.StatementBalance is decimal statement ? statement - (system - outIn + outOut) : null);
    }
}
