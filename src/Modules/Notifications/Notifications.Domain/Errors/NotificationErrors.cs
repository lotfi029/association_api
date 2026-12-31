using SharedKernel;

namespace Notifications.Domain.Errors;

internal static class NotificationErrors
{
    /// <summary>Also for another person's notification, and for one whose records the reader may no longer act on.</summary>
    public static readonly Error NotFound = Error.NotFound("Notification.NotFound", "The notification was not found.");

    /// <summary>Also for a kind the caller can't receive, and for one whose number is not kept here.</summary>
    public static readonly Error KindNotFound = Error.NotFound("Notification.KindNotFound", "The notification kind was not found.");
}
