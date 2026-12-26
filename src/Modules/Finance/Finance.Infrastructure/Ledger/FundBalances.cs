using Finance.Domain.Accounts;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Ledger;

/// <summary>What one fund's own movements on one account add up to.</summary>
internal sealed record FundAccountSum(Guid FundId, Guid AccountId, decimal Amount);

/// <summary>One fund's part of one account: <paramref name="Amount"/> is that fund's money on it, NOT the account's balance
/// (<c>Account.Balance</c>, every fund's money together). It may be below zero while the account's is not.</summary>
internal sealed record FundAccountPart(Guid FundId, FinancialAccount Account, decimal Amount);

/// <summary>
/// The fund balance rule, in one place: a fund's balance is the sum of ITS OWN movements (<c>fin.MoneyLedger</c> by
/// <c>FundId</c>), and it is bank or cash by the type of the account each movement is on. Nothing stores it. An account's
/// balance stays <c>FinancialAccounts.Balance</c>; the parts of all funds on an account add up to it.
/// <para>
/// <b>The caller gives the ledger rows that count</b>: gated (<c>ApplyFundScope</c>), and narrowed to a fund or a date when it
/// wants one. Every read here is one or two commands whatever the number of funds.
/// </para>
/// </summary>
internal static class FundBalances
{
    /// <summary>The sum itself: per fund and account, one command.</summary>
    public static Task<List<FundAccountSum>> SumsAsync(IQueryable<MoneyLedgerEntry> ledger, CancellationToken ct) =>
        ledger.GroupBy(e => new { e.FundId, e.AccountId })
            .Select(g => new FundAccountSum(g.Key.FundId, g.Key.AccountId, g.Sum(e => e.Amount)))
            .ToListAsync(ct);

    /// <summary>Each fund's balance. A fund without a movement is not in the answer: its balance is 0.</summary>
    public static async Task<Dictionary<Guid, decimal>> TotalsAsync(IQueryable<MoneyLedgerEntry> ledger, CancellationToken ct) =>
        (await SumsAsync(ledger, ct)).GroupBy(s => s.FundId).ToDictionary(g => g.Key, g => g.Sum(s => s.Amount));

    /// <summary>Each fund's part of each account, by account type then number: the accounts <paramref name="ledger"/> has a
    /// movement on, and <paramref name="owned"/> - the accounts that belong to a fund today (gated by the caller), at 0 when
    /// their fund has no movement on them. So an account two funds use is there once for each. Two commands.</summary>
#pragma warning disable AMS0002 // the accounts under movements the caller already scope-checked, plus the gated `owned`: a fund's money may lie on another fund's account
    public static async Task<List<FundAccountPart>> PartsAsync(
        FinanceDbContext db, IQueryable<MoneyLedgerEntry> ledger, IQueryable<FinancialAccount> owned, CancellationToken ct)
    {
        List<FundAccountSum> sums = await SumsAsync(ledger, ct);
        Guid[] ids = [.. sums.Select(s => s.AccountId).Distinct()];
        var accounts = await db.FinancialAccounts.AsNoTracking()
            .Select(a => new { Account = a, Owned = owned.Any(o => o.Id == a.Id) })
            .Where(x => x.Owned || ids.Contains(x.Account.Id))
            .OrderBy(x => x.Account.Type).ThenBy(x => x.Account.Number)
            .ToListAsync(ct);

        ILookup<Guid, FundAccountSum> byAccount = sums.ToLookup(s => s.AccountId);
        return [.. accounts.SelectMany(x =>
        {
            IEnumerable<FundAccountPart> parts = byAccount[x.Account.Id].Select(s => new FundAccountPart(s.FundId, x.Account, s.Amount));
            return x.Owned && !byAccount[x.Account.Id].Any(s => s.FundId == x.Account.FundId)
                ? parts.Prepend(new FundAccountPart(x.Account.FundId, x.Account, 0m))
                : parts;
        })];
    }
#pragma warning restore AMS0002

    /// <summary>The accounts a report on ONE fund lists: those <paramref name="ledger"/> (that fund's gated movements) has a
    /// movement on, and those that belong to it today (<paramref name="owned"/>, gated).</summary>
#pragma warning disable AMS0002 // as PartsAsync: named only because the caller's own fund has money on them
    public static IQueryable<FinancialAccount> AccountsOf(
        FinanceDbContext db, IQueryable<MoneyLedgerEntry> ledger, IQueryable<FinancialAccount> owned) =>
        db.FinancialAccounts.AsNoTracking()
            .Where(a => owned.Any(o => o.Id == a.Id) || ledger.Select(e => e.AccountId).Contains(a.Id));
#pragma warning restore AMS0002
}
