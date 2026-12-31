using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Notifications.Application.Kinds;
using Notifications.Contracts;
using Notifications.Domain;
using Notifications.Domain.Errors;
using SharedKernel;

namespace Notifications.Application.Features;

internal sealed class GetNotificationHandler(MyNotifications mine) : IQueryHandler<GetNotificationQuery, NotificationDetail>
{
    public async Task<Result<NotificationDetail>> HandleAsync(GetNotificationQuery query, CancellationToken ct = default)
    {
        ReadableNotifications readable = await mine.GetAsync(ct);
        Notification? notification = await readable.All.AsNoTracking().SingleOrDefaultAsync(n => n.Id == query.Id, ct);
        if (notification is null)
        {
            return NotificationErrors.NotFound;
        }

        IQueryable<NotificationMatter> links = readable.Links.Where(l => l.NotificationId == query.Id);
        int total = await links.CountAsync(ct);
        KindDefinition kind = KindCatalogue.Of(notification.Kind);
        List<NotificationRecord> records = await links
            .Where(l => kind.OnlyInforms || l.Matter.SolvedAtUtc == null)
            .OrderBy(l => l.Matter.NameAr).ThenBy(l => l.MatterId)
            .Select(l => new NotificationRecord(l.Matter.OpensId ?? l.Matter.RecordId, l.Matter.NameAr))
            .ToListAsync(ct);

        return new NotificationDetail(notification.Id, notification.Kind, kind.Module, kind.TitleAr(notification, total), total, records);
    }
}
