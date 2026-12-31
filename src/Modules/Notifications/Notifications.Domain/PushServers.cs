namespace Notifications.Domain;

/// <summary>Whose push servers we send to (ADR-NTF-2): Google, Apple, Mozilla and Microsoft, and nobody else.</summary>
internal static class PushServers
{
    private const string Google = "fcm.googleapis.com";

    // Apple, Mozilla and Microsoft have several servers each.
    private static readonly string[] Domains = [".push.apple.com", ".push.services.mozilla.com", ".notify.windows.com"];

    /// <param name="address">What a browser gave.</param>
    /// <param name="extraOrigin">One more that is accepted, scheme, host and port (<c>http://push:8080</c>): the false server of a test stack.</param>
    public static bool Accept(Uri address, string? extraOrigin)
    {
        if (!string.IsNullOrEmpty(extraOrigin) && address.GetLeftPart(UriPartial.Authority) == extraOrigin)
        {
            return true;
        }

        return address.Scheme == Uri.UriSchemeHttps && address.IsDefaultPort && address.UserInfo.Length == 0
            && (address.Host == Google || Array.Exists(Domains, d => address.Host.EndsWith(d, StringComparison.Ordinal)));
    }
}
