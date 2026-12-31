using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Notifications.Domain;
using Notifications.Domain.Errors;
using Notifications.Infrastructure;
using SharedKernel;

namespace Notifications.Application.Features;

internal sealed class MarkNotificationReadHandler(NotificationsDbContext db, MyNotifications mine, TimeProvider timeProvider) : ICommandHandler<MarkNotificationReadCommand>
{
    public async Task<Result> HandleAsync(MarkNotificationReadCommand command, CancellationToken ct = default)
    {
        ReadableNotifications readable = await mine.GetAsync(ct);
        Notification? notification = await readable.All.SingleOrDefaultAsync(n => n.Id == command.Id, ct);
        if (notification is null)
        {
            return Result.Failure(NotificationErrors.NotFound);
        }

        notification.Read(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class MarkAllNotificationsReadHandler(MyNotifications mine, TimeProvider timeProvider) : ICommandHandler<MarkAllNotificationsReadCommand>
{
    public async Task<Result> HandleAsync(MarkAllNotificationsReadCommand command, CancellationToken ct = default)
    {
        ReadableNotifications readable = await mine.GetAsync(ct);
        DateTimeOffset? now = timeProvider.GetUtcNow();
        await readable.All.Where(n => n.ReadAtUtc == null).ExecuteUpdateAsync(set => set.SetProperty(n => n.ReadAtUtc, now), ct);
        return Result.Success();
    }
}
