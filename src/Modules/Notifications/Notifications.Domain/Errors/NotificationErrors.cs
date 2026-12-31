using SharedKernel;

namespace Notifications.Domain.Errors;

internal static class NotificationErrors
{
    /// <summary>Also for another person's notification, and for one whose records the reader may no longer act on.</summary>
    public static readonly Error NotFound = Error.NotFound("Notification.NotFound", "The notification was not found.");

    /// <summary>Also for a kind the caller can't receive, and for one whose number is not kept here.</summary>
    public static readonly Error KindNotFound = Error.NotFound("Notification.KindNotFound", "The notification kind was not found.");

    /// <summary>The server has no key for web push (association_docs#306).</summary>
    public static readonly Error PushOff = Error.NotFound("Push.Off", "Notifications on a device are not available.");

    /// <summary>The browser's push server is not one of <see cref="PushServers"/>.</summary>
    public static readonly Error PushAddressRefused = Error.BadRequest("Push.AddressRefused", "This browser does not support notifications on the device.");

    /// <summary>Also for one whose owner is another employee now.</summary>
    public static readonly Error DeviceNotFound = Error.NotFound("Push.DeviceNotFound", "The device was not found.");
}
