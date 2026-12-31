using Notifications.Domain;

namespace Notifications.Infrastructure.Pushing;

/// <summary>Sends one push, sealed for its device, to the push server of the browser's maker.</summary>
internal interface IPushSender
{
    /// <summary>One try, no more.</summary>
    /// <returns>The server's status, or null when it gave no answer in time.</returns>
    Task<int?> SendAsync(PushAddress device, PushMessage message, CancellationToken ct);
}

/// <summary>What the browser's script receives, as JSON (association_docs#306): the title, and nothing else that a person can read.</summary>
/// <param name="Title">What the screen shows.</param>
/// <param name="Tag">The mark: a push with the same one replaces the first, when it was sent twice.</param>
/// <param name="NotificationId">What a click opens; null: the list.</param>
internal sealed record PushMessage(string Title, string Tag, Guid? NotificationId);
