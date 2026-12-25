using System.ComponentModel.DataAnnotations;

namespace Hr.Infrastructure.Authentication;

/// <summary>
/// SEC-3: the browser session. The refresh token lives in an HttpOnly cookie, never in a response
/// body; a session lasts one work day at most and ends sooner when nothing refreshes it.
/// </summary>
internal sealed class AuthSessionOptions
{
    public const string SectionName = "Auth";

    /// <summary>The refresh cookie's name.</summary>
    [Required, RegularExpression("^[A-Za-z0-9_]+$")]
    public string CookieName { get; init; } = "ams_rt";

    /// <summary>A session ends this many hours after its sign-in, whatever happens in between.</summary>
    [Range(1, 24)]
    public int SessionMaxHours { get; init; } = 10;

    /// <summary>A refresh token not used for this many minutes expires. The access token lives 15
    /// minutes, so an open tab refreshes well inside this.</summary>
    [Range(16, 240)]
    public int IdleMinutes { get; init; } = 30;

    /// <summary>A replaced refresh token is accepted again for this many seconds while its replacement
    /// is unused, so a browser that never received the answer can ask again. 0 = off.</summary>
    [Range(0, 60)]
    public int RefreshRetrySeconds { get; init; } = 30;

    /// <summary>Failed sign-ins from one IP address in <see cref="IpFailureWindowMinutes"/> that
    /// block further sign-ins from it for the same number of minutes.</summary>
    [Range(5, 1000)]
    public int IpFailureLimit { get; init; } = 30;

    [Range(1, 240)]
    public int IpFailureWindowMinutes { get; init; } = 15;
}
