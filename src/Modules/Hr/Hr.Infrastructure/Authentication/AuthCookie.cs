using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Hr.Infrastructure.Authentication;

/// <summary>
/// SEC-3: the refresh token's cookie and the Origin rule for the routes that read it.
/// <list type="bullet">
/// <item>HttpOnly (page script can't read it), SameSite=Strict (never sent from another site),
/// Secure outside Development, Path <c>/api/auth</c> (sent only to the auth routes), and a lifetime
/// equal to what is left of the session.</item>
/// <item>A request that carries an <c>Origin</c> header must come from the API's own origin or one of
/// <c>Cors:AllowedOrigins</c>. Browsers send Origin on every POST, so a page on another site is
/// refused; a script with no Origin header has no browser cookie to abuse.</item>
/// </list>
/// </summary>
internal static class AuthCookie
{
    public const string Path = "/api/auth";

    public static string? Read(HttpContext http) =>
        http.Request.Cookies.TryGetValue(Options(http).CookieName, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;

    public static void Write(HttpContext http, string rawToken, DateTimeOffset expiresAt) =>
        http.Response.Cookies.Append(Options(http).CookieName, rawToken, Build(http, expiresAt));

    public static void Delete(HttpContext http) =>
        http.Response.Cookies.Delete(Options(http).CookieName, Build(http, null));

    public static bool OriginAllowed(HttpContext http)
    {
        string? origin = http.Request.Headers.Origin;
        if (string.IsNullOrEmpty(origin))
        {
            return true;
        }

        string own = $"{http.Request.Scheme}://{http.Request.Host}";
        if (string.Equals(origin, own, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string[] allowed = http.RequestServices.GetRequiredService<IConfiguration>()
            .GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        return allowed.Any(a => string.Equals(a.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase));
    }

    private static CookieOptions Build(HttpContext http, DateTimeOffset? expiresAt)
    {
        bool development = http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = !development || http.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = Path,
            Expires = expiresAt,
            IsEssential = true,
        };
    }

    private static AuthSessionOptions Options(HttpContext http) =>
        http.RequestServices.GetRequiredService<IOptions<AuthSessionOptions>>().Value;
}
