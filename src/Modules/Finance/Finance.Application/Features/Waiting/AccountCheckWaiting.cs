using BuildingBlocks;
using Finance.Application.Features.Accounts;
using Finance.Contracts;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Finance.Application.Features.Waiting;

/// <summary>Kind 32: the accounts of «لم تُراجَع» on the finance home (<see cref="AccountChecks"/>). An account holds every fund's money, so only
/// who has all the funds may check it, as the check itself asks.</summary>
internal sealed class AccountCheckWaiting(FinanceDbContext db, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [FinanceKinds.AccountNotChecked];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        int days = await AccountChecks.DaysAsync(db, ct);
        return
        [
            .. (await AccountChecks.NotCheckedAsync(db, EveryFund.Instance, OrganizationCalendar.Today(timeProvider), days, ct))
                .Select(a => new WaitingRecord(FinanceKinds.AccountNotChecked, a.Account.Id, a.Account.NameAr, [FinancePermissions.Reconciliation.Prepare], Days: days)
                {
                    AllFunds = true,
                }),
        ];
    }
}
