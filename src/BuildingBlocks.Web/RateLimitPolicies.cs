namespace BuildingBlocks.Web;

/// <summary>
/// Named rate-limit policies, registered once in <c>Api.DI.AddApi</c> and referenced by name from
/// the endpoint that needs one - same split as dms-modular's own <c>RateLimitPolicies</c>: this
/// constant lives here (not in <c>Api</c>) because a rate-limit policy is applied per-endpoint via
/// <c>.RequireRateLimiting(name)</c> from inside <c>Hr.Infrastructure</c>, which has no reference
/// to <c>Api</c> and shouldn't gain one just for a string constant.
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>
    /// H3: <c>/login</c>, <c>/refresh</c> and <c>/change-password</c> all share this one
    /// fixed-window, IP-keyed policy - three separate policies would mean three separate places
    /// to get the limit wrong, and all three exist to blunt the same threat (a script hammering
    /// the auth surface, credential spraying across accounts rather than one account's own
    /// Identity lockout). Login is anonymous and reachable from the internet, unlike the WPF app
    /// it replaces - Identity's own <c>AccessFailedCount</c> lockout is per-account and does not
    /// stop that. See <c>Api.DI.AddApi</c>'s registration for the window/limit values.
    /// </summary>
    public const string HrAuth = "hr-auth";
}
