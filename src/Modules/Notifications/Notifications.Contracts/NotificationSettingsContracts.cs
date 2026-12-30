using BuildingBlocks.Messaging;

namespace Notifications.Contracts;

/// <summary>A kind the caller can receive now. <see cref="IsOn"/> is false once they turned it off for themselves.
/// <see cref="Number"/> is the number it follows, for everyone: days, or hours for a kind that counts them; null when it follows none.</summary>
public sealed record MyNotificationKind(int Kind, string Module, bool IsOn, int? Number);

/// <summary>The kinds the caller can receive, by the permissions they hold this moment, in the order of the owner's list.</summary>
public sealed record GetMyNotificationKindsQuery : IQuery<IReadOnlyList<MyNotificationKind>>;

/// <summary>For the caller alone. Off: nothing new of the kind reaches them, and what they have stays. On again: they are told of what
/// comes from then on.</summary>
public sealed record TurnNotificationKindCommand(int Kind, bool? IsOn) : ICommand, IQuietCommand;

/// <summary>A number of days that the center keeps (<see cref="Days.INotificationDays"/>).</summary>
public sealed record NotificationKindDays(int Kind, int Days);

public sealed record GetNotificationDaysQuery : IQuery<IReadOnlyList<NotificationKindDays>>;

/// <summary>For everyone, from the next check.</summary>
public sealed record SetNotificationDaysCommand(int Kind, int Days) : ICommand;
