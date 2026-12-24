namespace BuildingBlocks.Web;

/// <summary>
/// Named rate-limit policies, registered once in <c>Api.DI.AddApi</c> and referenced by name from
/// the endpoint that needs one - same split as dms-modular's own <c>RateLimitPolicies</c>: this
/// constant lives here (not in <c>Api</c>) because a rate-limit policy is applied per-endpoint via
/// <c>.RequireRateLimiting(name)</c> from inside <c>Hr.Infrastructure</c>, which has no reference
/// to <c>Api</c> and shouldn't gain one just for a string constant.
/// <para>
/// <b>RV2 (X-M4 / HR-L9): three policies, not one.</b> H3 put login, refresh, change-password and
/// revoke in one 10-per-minute bucket per client IP. Behind a proxy or an office NAT every user shares
/// that IP, so a handful of logins starved the SPA's silent refresh (429) and users lost their
/// sessions. Each policy is still fixed-window and keyed on the client IP (the real one when
/// forwarded headers come from a trusted proxy - see <c>Api.DI</c>). Values are in <c>Api.DI</c>.
/// </para>
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>/login: the brute-force surface - stays strict (10 per minute per IP).</summary>
    public const string HrLogin = "hr-login";

    /// <summary>/refresh: a valid refresh token is already a strong secret; the SPA refreshes about every
    /// 15 minutes per user, so this is looser (60 per minute per IP).</summary>
    public const string HrRefresh = "hr-refresh";

    /// <summary>/change-password and /revoke: authenticated self-service (20 per minute per IP).</summary>
    public const string HrAccount = "hr-account";

    /// <summary>OP-80: the sign-in panel's public read, one per opening of the page - 120 per minute per IP, apart from
    /// <see cref="HrLogin"/> so that opening the page never uses up a sign-in attempt (an office shares one IP).</summary>
    public const string SignInPanel = "sign-in-panel";

    /// <summary>FC A4: the family export renders a whole file per call - 20 per minute per IP.</summary>
    public const string FamilyExport = "family-export";

    /// <summary>EXP-1: <c>POST /api/exports/xlsx</c> turns a CSV the web built into a styled Excel file - 30 per minute per IP.</summary>
    public const string ExcelExport = "excel-export";
}
