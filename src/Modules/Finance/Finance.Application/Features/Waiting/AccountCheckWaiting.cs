using BuildingBlocks;
using Finance.Application.Features.Accounts;
using Finance.Contracts;
using Finance.Infrastructure;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Finance.Application.Features.Waiting;

/// <summary>Kind 32: the accounts of «لم تُراجَع» on the finance home (<see cref="AccountChecks"/>). An account holds every fund's money, so only
/// who has all the funds may check it, as the check itself asks.</summary>
internal sealed class AccountCheckWaiting(FinanceDbContext db, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [FinanceKinds.AccountNotChecked];

    public bool IsMorning => true;

#pragma warning disable AMS0002 // nobody is asking: an account is told only to who reaches every fund (WaitingRecord.AllFunds)
    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        int days = await AccountChecks.DaysAsync(db, ct);
        return
        [
            .. (await AccountChecks.NotCheckedAsync(db, db.FinancialAccounts, OrganizationCalendar.Today(timeProvider), days, ct))
                .Select(a => new WaitingRecord(FinanceKinds.AccountNotChecked, a.Account.Id, a.Account.NameAr, [FinancePermissions.Reconciliation.Prepare], Days: days)
                {
                    AllFunds = true,
                }),
        ];
    }
#pragma warning restore AMS0002
}
