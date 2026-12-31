using Finance.Domain.Accounts;
using Finance.Domain.Settings;
using Finance.Infrastructure;
using Finance.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace Finance.Application.Features.Accounts;

/// <summary>An account to count or to check, with the day its last check reached (null: never checked).</summary>
internal sealed record AccountNotChecked(FinancialAccount Account, DateOnly? LastChecked);

/// <summary>The accounts that went without a cash count or a bank check for longer than the setting: one rule for the finance home and for
/// the notification.</summary>
internal static class AccountChecks
{
    public static Task<int> DaysAsync(FinanceDbContext db, CancellationToken ct) =>
        FinanceSettingsReader.GetIntAsync(db, FinanceSettingKeys.AccountsCheckAfterDays, 30, ct);

    /// <summary>The active accounts last checked more than <paramref name="days"/> ago; one never checked counts from its opening day.</summary>
    /// <param name="ofCaller">The accounts to look at: those in the funds of whoever asks.</param>
    public static async Task<IReadOnlyList<AccountNotChecked>> NotCheckedAsync(
        FinanceDbContext db, IQueryable<FinancialAccount> ofCaller, DateOnly today, int days, CancellationToken ct)
    {
        List<FinancialAccount> accounts = await ofCaller.AsNoTracking()
            .Where(a => a.IsActive).OrderBy(a => a.Type).ThenBy(a => a.Number).ToListAsync(ct);
        // FRD-A3: the one «last reconciled» rule, shared with the accounts list and window.
        Dictionary<Guid, DateOnly> reconciled = await AccountFigures.LastReconciledAsync(db, [.. accounts.Select(a => a.Id)], ct);
        DateOnly before = today.AddDays(-days);
        return
        [
            .. from account in accounts
               let last = reconciled.TryGetValue(account.Id, out DateOnly asOf) ? asOf : (DateOnly?)null
               where (last ?? account.OpeningDate) < before
               select new AccountNotChecked(account, last),
        ];
    }
}
