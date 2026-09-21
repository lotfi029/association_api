using BuildingBlocks.Messaging;

namespace Hr.Contracts.Auth;

/// <summary>FR-LOG-001. No <see cref="Hr.Contracts.IEmployeeContext"/>/scope decorator applies
/// here - pre-authentication, there is no caller identity yet to scope against.</summary>
public sealed record LoginCommand(string UserNameOrEmail, string Password) : ICommand<AuthTokenResponse>;

/// <summary>Rotates a refresh token: the presented token is revoked and replaced atomically with
/// a new (access, refresh) pair. Presenting an already-rotated (reused) token revokes the whole
/// chain - see the handler's own remarks.</summary>
public sealed record RefreshTokenCommand(string RefreshToken) : ICommand<AuthTokenResponse>;

/// <summary>Logout. Self-service by construction - the endpoint resolves
/// <see cref="EmployeeId"/> from the authenticated caller's own claims, never from the request
/// body, so this can only ever revoke the caller's own token.</summary>
public sealed record RevokeTokenCommand(Guid EmployeeId, string RefreshToken) : ICommand;

/// <summary>FR-ACT-006. Self-service - <see cref="EmployeeId"/> is resolved from the
/// authenticated caller's own claims by the endpoint, never client-supplied, so this can only
/// ever change the caller's own password. (The separate ResetPassword feature, H12, is the
/// admin path that can target another employee - gated by HR.Employees.ResetPassword.)</summary>
public sealed record ChangePasswordCommand(Guid EmployeeId, string CurrentPassword, string NewPassword) : ICommand;

/// <param name="MustChangePassword">FIX-3 (post-review F3). While this is <see langword="true"/>,
/// every route except <c>POST /api/auth/change-password</c> answers 401 with
/// <c>error_description="must_change_password"</c> (see <c>TokenSessionRevalidation</c>) - and
/// that 401 is not itself a signal to refresh: a refresh call will succeed and return an equally
/// restricted token (see <c>RefreshTokenHandler</c>'s own remarks for why refresh deliberately
/// reports this rather than rejecting on it). A client should read this field instead of treating
/// the 401 as an expired-token signal.</param>
public sealed record AuthTokenResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    bool MustChangePassword);
