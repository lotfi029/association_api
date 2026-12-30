using Finance.Application.Features.Accounts;
using Finance.Infrastructure;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;

namespace Finance.Application.Features.Waiting;

/// <summary>The number of kind 32: the days of <see cref="AccountChecks"/>, a finance setting.</summary>
internal sealed class FinanceNumbers(FinanceDbContext db) : IKindNumbers
{
    public async Task<IReadOnlyDictionary<int, int>> GetAsync(CancellationToken ct = default) =>
        new Dictionary<int, int> { [FinanceKinds.AccountNotChecked] = await AccountChecks.DaysAsync(db, ct) };
}
