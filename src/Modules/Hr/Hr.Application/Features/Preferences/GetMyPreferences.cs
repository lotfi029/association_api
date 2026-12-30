using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts.Preferences;
using Hr.Domain.Preferences;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using SharedKernel;

namespace Hr.Application.Features.Preferences;

/// <summary>OP-71: the caller's own pins (any signed-in employee, no permission).</summary>
internal sealed class GetMyPreferencesHandler(HrDbContext db, ICurrentUser currentUser, INotificationBell bell) : IQueryHandler<GetMyPreferencesQuery, MyPreferences>
{
    public async Task<Result<MyPreferences>> HandleAsync(GetMyPreferencesQuery query, CancellationToken ct = default)
    {
        var me = Guid.Parse(currentUser.UserId!);
        EmployeePreferences? row = await db.EmployeePreferences.AsNoTracking().FirstOrDefaultAsync(p => p.EmployeeId == me, ct);
        MyPreferences saved = row is null ? new MyPreferences([], [], []) : row.ToContract();
        return saved with { NotificationsBell = await bell.IsOpenForAsync(me, ct) };
    }
}
