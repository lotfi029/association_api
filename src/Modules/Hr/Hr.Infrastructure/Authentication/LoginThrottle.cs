using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hr.Infrastructure.Authentication;

/// <summary>
/// SEC-3: counts failed sign-ins per client IP in <c>hr.login_throttles</c> and refuses sign-ins from
/// an IP that failed <see cref="AuthSessionOptions.IpFailureLimit"/> times in the window, for the
/// window's length. Identity's own lockout already protects each account (5 failures, 30 minutes);
/// this one stops one address from trying many accounts. A refused sign-in gets the same
/// <c>Auth.InvalidCredentials</c> answer as a wrong password, so it tells nothing.
/// <para>Failures are written through a fresh scope: the login command's own transaction rolls back
/// on its failure result (the H3 lesson - see <c>LoginHandler</c>).</para>
/// </summary>
internal static class LoginThrottle
{
    public static string KeyFor(string? ip) => "ip:" + (string.IsNullOrWhiteSpace(ip) ? "unknown" : ip.Trim());

    public static async Task<bool> IsBlockedAsync(HrDbContext db, string key, DateTimeOffset now, CancellationToken ct)
    {
        List<DateTimeOffset?> rows = await db.Database
            .SqlQuery<DateTimeOffset?>($"""SELECT "BlockedUntil" AS "Value" FROM hr.login_throttles WHERE "Key" = {key}""")
            .ToListAsync(ct);
        return rows is [{ } until] && until > now;
    }

    public static async Task RecordFailureAsync(
        IServiceScopeFactory scopeFactory, string key, DateTimeOffset now, AuthSessionOptions options, CancellationToken ct)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        HrDbContext db = scope.ServiceProvider.GetRequiredService<HrDbContext>();
        DateTimeOffset windowStart = now.AddMinutes(-options.IpFailureWindowMinutes);
        DateTimeOffset blockUntil = now.AddMinutes(options.IpFailureWindowMinutes);
        int limit = options.IpFailureLimit;

        // One statement: a window that has passed starts again at 1; reaching the limit sets the block.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO hr.login_throttles ("Key", "Failures", "WindowStartedAt", "BlockedUntil")
            VALUES ({key}, 1, {now}, NULL)
            ON CONFLICT ("Key") DO UPDATE SET
                "Failures" = CASE WHEN hr.login_throttles."WindowStartedAt" < {windowStart} THEN 1
                                  ELSE hr.login_throttles."Failures" + 1 END,
                "WindowStartedAt" = CASE WHEN hr.login_throttles."WindowStartedAt" < {windowStart} THEN {now}
                                         ELSE hr.login_throttles."WindowStartedAt" END,
                "BlockedUntil" = CASE WHEN hr.login_throttles."WindowStartedAt" >= {windowStart}
                                            AND hr.login_throttles."Failures" + 1 >= {limit} THEN {blockUntil}
                                       ELSE hr.login_throttles."BlockedUntil" END
            """, ct);
    }
}
