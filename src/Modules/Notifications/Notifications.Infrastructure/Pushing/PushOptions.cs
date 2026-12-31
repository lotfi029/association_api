using System.Buffers.Text;

namespace Notifications.Infrastructure.Pushing;

/// <summary>Web push (association_docs#306). With no key it is off: nothing is saved or sent, its routes are refused, and the web shows nothing
/// of it.</summary>
internal sealed class PushOptions
{
    public const string SectionName = "Notifications:Push";

    /// <summary>The P-256 key pair by which the push servers know us, as browsers write one (base64url): the public point, and the number.</summary>
    public string? PublicKey { get; init; }

    public string? PrivateKey { get; init; }

    /// <summary>The contact given to the push servers: the site's own address.</summary>
    public string? Subject { get; init; }

    /// <summary>One more origin that is accepted as a push server, for the false one of a test stack. Production never sets it.</summary>
    public string? ExtraOrigin { get; init; }

    public bool IsOn => !string.IsNullOrEmpty(PublicKey);

    /// <summary>All of it, or no key at all: half a key would fail at the first push, when nobody looks.</summary>
    public bool IsWhole => IsOn
        ? IsBytes(PublicKey, 65) && IsBytes(PrivateKey, 32) && Uri.TryCreate(Subject, UriKind.Absolute, out Uri? subject) && subject.Scheme == Uri.UriSchemeHttps
        : string.IsNullOrEmpty(PrivateKey);

    /// <summary>It is base64url of exactly so many bytes.</summary>
    public static bool IsBytes(string? text, int length) => Base64Url.IsValid(text, out int decoded) && decoded == length;
}
