using Hr.Contracts;
using Microsoft.Extensions.Options;
using Notifications.Contracts;

namespace Notifications.Infrastructure;

internal sealed class NotificationBell(IEmployeeAccessReader access, IOptions<NotificationOptions> options) : INotificationBell
{
    public async Task<bool> IsOpenForAsync(Guid employeeId, CancellationToken ct = default) =>
        options.Value.OpenForAll || await access.GetAsync(employeeId, ct) is { IsAdmin: true };
}
