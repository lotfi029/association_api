using BuildingBlocks;
using Hr.Application.Features.Permissions;
using Hr.Contracts;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Hr.Application.Features.Waiting;

/// <summary>Kind 37: the exceptions that the employees page says end soon, by its own rule and its own number of days.</summary>
internal sealed class ExceptionWaiting(HrDbContext db, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [EmployeeKinds.ExceptionEnding];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        var ending = await ExpiringSoon.Of(db, timeProvider.GetUtcNow(), await ExpiringSoon.NoticeDaysAsync(db, ct))
            .Select(o => new { o.Id, o.ExpiresAt, NameAr = o.User.FirstNameAr + " " + o.User.LastNameAr, o.User.DepartmentId })
            .ToListAsync(ct);

        return
        [
            .. ending.Select(o => new WaitingRecord(
                EmployeeKinds.ExceptionEnding, o.Id, o.NameAr, [HrPermissions.Employees.AssignPermissions], OrganizationCalendar.ToLocalDate(o.ExpiresAt!.Value))
            {
                DepartmentId = o.DepartmentId,
            }),
        ];
    }
}
