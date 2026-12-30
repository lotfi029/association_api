using BuildingBlocks.Messaging;

namespace Hr.Contracts.Auth;

/// <summary>FR-LOG-001. No <see cref="Hr.Contracts.IEmployeeContext"/>/scope decorator applies
/// here - pre-authentication, there is no caller identity yet to scope against.
/// <para>SEC-3: <see cref="ClientIp"/> is set by the endpoint from the connection (after the
/// trusted proxy headers), never from the request body; it keys the per-address sign-in throttle.</para></summary>
public sealed record LoginCommand(string UserNameOrEmail, string Password, string? ClientIp = null) : ICommand<AuthTokenResponse>, IQuietCommand;

/// <summary>Rotates a refresh token: the presented token is revoked and replaced atomically with
/// a new (access, refresh) pair. Presenting an already-rotated (reused) token revokes every active
/// token of the employee, unless it is a short retry after a lost answer or lost a race - see the
/// handler's own remarks.</summary>
public sealed record RefreshTokenCommand(string RefreshToken) : ICommand<AuthTokenResponse>, IQuietCommand;

/// <summary>Logout. SEC-3: the token comes from the caller's own HttpOnly cookie, so this can only
/// ever end the session that cookie belongs to - every token of that session is revoked.</summary>
public sealed record RevokeTokenCommand(string RefreshToken) : ICommand, IQuietCommand;

/// <summary>FR-ACT-006. Self-service - <see cref="EmployeeId"/> is resolved from the
/// authenticated caller's own claims by the endpoint, never client-supplied, so this can only
/// ever change the caller's own password. (The separate ResetPassword feature, H12, is the
/// admin path that can target another employee - gated by HR.Employees.ResetPassword.)</summary>
public sealed record ChangePasswordCommand(Guid EmployeeId, string CurrentPassword, string NewPassword) : ICommand;

/// <summary>The rules a new password must meet, as <see cref="ChangePasswordCommand"/> enforces them -
/// for the change-password page, so any signed-in person reads them, also one who must change their
/// password. The password's maximum age and who edited the rules stay in the settings read
/// (<c>Hr.Contracts.Settings.PasswordPolicy</c>, Settings.View). <see cref="HistoryCount"/> 0 = no
/// reuse check.</summary>
public sealed record PasswordRules(
    int MinLength, bool RequireUppercase, bool RequireLowercase, bool RequireDigit, bool RequireSymbol, int HistoryCount);

public sealed record GetPasswordRulesQuery : IQuery<PasswordRules>;

/// <param name="MustChangePassword">FIX-3 (post-review F3). While this is <see langword="true"/>,
/// every route except <c>POST /api/auth/change-password</c> and
/// <c>GET /api/auth/password-rules</c> answers 401 with
/// <c>error_description="must_change_password"</c> (see <c>TokenSessionRevalidation</c>) - and
/// that 401 is not itself a signal to refresh: a refresh call will succeed and return an equally
/// restricted token (see <c>RefreshTokenHandler</c>'s own remarks for why refresh deliberately
/// reports this rather than rejecting on it). A client should read this field instead of treating
/// the 401 as an expired-token signal.</param>
/// <param name="RefreshToken">SEC-3: never serialised to a client. The endpoint puts it in the
/// HttpOnly cookie and answers <see cref="AuthSessionResponse"/>.</param>
/// <param name="SessionExpiresAt">SEC-3: when the session ends whatever happens (sign-in + one work day).</param>
public sealed record AuthTokenResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    DateTimeOffset SessionExpiresAt,
    bool MustChangePassword);

/// <summary>SEC-3: what <c>/api/auth/login</c> and <c>/api/auth/refresh</c> answer. No refresh token:
/// it travels only in the HttpOnly cookie, which page script can't read.</summary>
public sealed record AuthSessionResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    DateTimeOffset SessionExpiresAt,
    bool MustChangePassword);
