using BuildingBlocks.Messaging;

namespace Notifications.Contracts;

/// <summary>A row of the list. <see cref="LineAr"/> names up to two records, or says how many remain once some are finished.
/// <see cref="Total"/> is how many records it was sent with, <see cref="Remaining"/> how many of them still wait.
/// <see cref="IsDone"/> («تم»): nothing waits in it any more, and it is never unread.
/// <see cref="IsLate"/> («متأخر»): the day of what it was sent with has passed, and something in it still waits.
/// <para>One that only informs is never done: all of its records remain, and it is unread until it is opened.</para></summary>
public sealed record NotificationRow(
    Guid Id, int Kind, string Module, string TitleAr, string LineAr, DateTimeOffset SentAtUtc, bool IsUnread, bool IsDone, int Total, int Remaining,
    bool IsLate);

/// <summary>A page of the list, and the modules the person has notifications from (whatever the filters are).</summary>
public sealed record NotificationList(IReadOnlyList<NotificationRow> Items, IReadOnlyList<string> Modules);

/// <summary>A record that still waits, or one that is informed of. The web knows from the kind what it opens for
/// <see cref="RecordId"/>.</summary>
public sealed record NotificationRecord(Guid RecordId, string NameAr);

/// <summary>One notification with the records that remain, by name.</summary>
public sealed record NotificationDetail(Guid Id, int Kind, string Module, string TitleAr, int Total, IReadOnlyList<NotificationRecord> Records);

public sealed record UnreadNotifications(int Unread);

// Every one of these is about the caller alone: no employee is named here, on the route or in the body.

/// <summary>Newest first. <see cref="Module"/> is one of the modules of <see cref="NotificationList"/>.</summary>
public sealed record GetNotificationsQuery(bool Unread, bool Waiting, string? Module, int? Page, int? PageSize) : IQuery<NotificationList>;

public sealed record GetUnreadNotificationsQuery : IQuery<UnreadNotifications>;

public sealed record GetNotificationQuery(Guid Id) : IQuery<NotificationDetail>;

public sealed record MarkNotificationReadCommand(Guid Id) : ICommand, IQuietCommand;

public sealed record MarkAllNotificationsReadCommand : ICommand, IQuietCommand;
