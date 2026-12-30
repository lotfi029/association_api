using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Application.Features.Permissions;
using Hr.Contracts;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Hr.Application.Features.Waiting;

/// <summary>Kinds 37 and 40: the exceptions that the employees page says end soon, by its own rule and its own number of days. Who gives
/// exceptions is told of the employee, and the employee of the permission.</summary>
internal sealed class ExceptionWaiting(HrDbContext db, IPermissionRegistry registry, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [EmployeeKinds.ExceptionEnding, EmployeeKinds.OwnExceptionEnding];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        var ending = await ExpiringSoon.Of(db, timeProvider.GetUtcNow(), await ExpiringSoon.NoticeDaysAsync(db, ct))
            .Select(o => new { o.Id, o.UserId, o.Permission, o.ExpiresAt, NameAr = o.User.FirstNameAr + " " + o.User.LastNameAr, o.User.DepartmentId })
            .ToListAsync(ct);

        var labels = registry.All.ToDictionary(p => p.Permission, p => p.LabelAr);
        return
        [
            .. ending.SelectMany(o =>
            {
                DateOnly endsOn = OrganizationCalendar.ToLocalDate(o.ExpiresAt!.Value);
                return new WaitingRecord[]
                {
                    new(EmployeeKinds.ExceptionEnding, o.Id, o.NameAr, [HrPermissions.Employees.AssignPermissions], endsOn)
                    {
                        OpensId = o.UserId,
                        DepartmentId = o.DepartmentId,
                    },
                    // A permission that is no longer in the catalog has no name to say.
                    new(EmployeeKinds.OwnExceptionEnding, o.Id, labels.GetValueOrDefault(o.Permission, string.Empty), [], endsOn) { OnlyEmployeeId = o.UserId },
                };
            }),
        ];
    }
}
