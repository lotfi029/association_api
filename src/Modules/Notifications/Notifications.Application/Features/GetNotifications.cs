using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Notifications.Application.Kinds;
using Notifications.Contracts;
using Notifications.Domain;
using SharedKernel;

namespace Notifications.Application.Features;

internal sealed class GetNotificationsValidator : AbstractValidator<GetNotificationsQuery>
{
    public GetNotificationsValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}

internal sealed class GetNotificationsHandler(MyNotifications mine) : IQueryHandler<GetNotificationsQuery, NotificationList>
{
    private const int NamesInLine = 2;

    public async Task<Result<NotificationList>> HandleAsync(GetNotificationsQuery query, CancellationToken ct = default)
    {
        ReadableNotifications readable = await mine.GetAsync(ct);
        int[] kinds = await readable.All.Select(n => n.Kind).Distinct().ToArrayAsync(ct);
        string[] modules = [.. kinds.Select(k => KindCatalogue.Of(k).Module).Distinct().Order(StringComparer.Ordinal)];

        IQueryable<Notification> asked = readable.All.AsNoTracking();
        if (query.Module is { } module)
        {
            int[] ofModule = [.. kinds.Where(k => KindCatalogue.Of(k).Module == module)];
            asked = asked.Where(n => ofModule.Contains(n.Kind));
        }

        if (query.Unread)
        {
            asked = readable.Unread(asked);
        }

        if (query.Waiting)
        {
            asked = readable.Waiting(asked);
        }

        PagedList<Notification> page = await asked.OrderByDescending(n => n.SentAtUtc).ThenByDescending(n => n.Id).ToPagedListAsync(query.Page, query.PageSize, ct);
        Guid[] ids = [.. page.Select(n => n.Id)];
        ILookup<Guid, RecordName> records = (await readable.Links.AsNoTracking()
                .Where(l => ids.Contains(l.NotificationId))
                .OrderBy(l => l.Matter.NameAr).ThenBy(l => l.MatterId)
                .Select(l => new { l.NotificationId, l.Matter.NameAr, IsSolved = l.Matter.SolvedAtUtc != null })
                .ToListAsync(ct))
            .ToLookup(l => l.NotificationId, l => new RecordName(l.NameAr, l.IsSolved));

        return new NotificationList(new PagedList<NotificationRow>([.. page.Select(n => ToRow(n, [.. records[n.Id]]))], page.TotalCount), modules);
    }

    private static NotificationRow ToRow(Notification notification, IReadOnlyList<RecordName> records)
    {
        KindDefinition kind = KindCatalogue.Of(notification.Kind);
        int remaining = kind.OnlyInforms ? records.Count : records.Count(r => !r.IsSolved);
        bool isDone = remaining == 0;
        string line = isDone || remaining == records.Count ? Names(records) : $"بقي {remaining} من {records.Count}";
        return new NotificationRow(
            notification.Id, notification.Kind, kind.Module, kind.TitleAr(notification, records.Count), line, notification.SentAtUtc,
            IsUnread: notification.ReadAtUtc is null && !isDone, isDone, records.Count, remaining,
            IsLate: notification.Stage == Stage.Late && !isDone);
    }

    /// <summary>«أرز، سكر +3»</summary>
    private static string Names(IReadOnlyList<RecordName> records)
    {
        string named = string.Join("، ", records.Take(NamesInLine).Select(r => r.NameAr));
        return records.Count > NamesInLine ? $"{named} +{records.Count - NamesInLine}" : named;
    }

    private sealed record RecordName(string NameAr, bool IsSolved);
}

internal sealed class GetUnreadNotificationsHandler(MyNotifications mine) : IQueryHandler<GetUnreadNotificationsQuery, UnreadNotifications>
{
    public async Task<Result<UnreadNotifications>> HandleAsync(GetUnreadNotificationsQuery query, CancellationToken ct = default)
    {
        ReadableNotifications readable = await mine.GetAsync(ct);
        return new UnreadNotifications(await readable.Unread(readable.All).CountAsync(ct));
    }
}
