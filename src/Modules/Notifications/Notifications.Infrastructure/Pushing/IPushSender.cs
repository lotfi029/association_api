using Notifications.Domain;

namespace Notifications.Infrastructure.Pushing;

/// <summary>Sends one push, sealed for its device, to the push server of the browser's maker.</summary>
internal interface IPushSender
{
    /// <summary>One try, no more.</summary>
    /// <param name="device">Where to.</param>
    /// <param name="message">What the device reads.</param>
    /// <param name="mark">The same for each try of one push: the server drops an earlier one that it still keeps. At most 32 letters and digits;
    /// the server reads it, so it says nothing.</param>
    /// <param name="keptFor">How long the server keeps it for a device that cannot be reached.</param>
    /// <param name="ct">Stops it.</param>
    Task<PushAnswer> SendAsync(PushAddress device, PushMessage message, string mark, TimeSpan keptFor, CancellationToken ct);
}

/// <summary>What the push server answered.</summary>
/// <param name="Status">Null when it gave no answer in time.</param>
/// <param name="TryAgainAt">When it wants the push again; null when it does not say.</param>
internal sealed record PushAnswer(int? Status, DateTimeOffset? TryAgainAt = null);

/// <summary>What the browser's script receives, as JSON (association_docs#306): the title, and nothing else that a person can read.</summary>
/// <param name="Title">What the screen shows.</param>
/// <param name="Tag">The mark: a push with the same one replaces the first, when it was sent twice.</param>
/// <param name="NotificationId">What a click opens; null: the list.</param>
internal sealed record PushMessage(string Title, string Tag, Guid? NotificationId);
