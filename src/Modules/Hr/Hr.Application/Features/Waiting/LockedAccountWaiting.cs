using Hr.Contracts;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Hr.Application.Features.Waiting;

/// <summary>Kind 34: the accounts that «الموظفون» shows as locked. The lock ends by itself after half an hour, with no save: the check
/// that runs by the clock sees it.</summary>
internal sealed class LockedAccountWaiting(HrDbContext db, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [EmployeeKinds.LockedAccount];

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        return
        [
            .. (await SignIns.Of(db).Where(e => e.LockoutEnd > now).AsNamed().ToListAsync(ct))
                .Select(e => e.Waiting(EmployeeKinds.LockedAccount, HrPermissions.Employees.Unlock)),
        ];
    }
}
