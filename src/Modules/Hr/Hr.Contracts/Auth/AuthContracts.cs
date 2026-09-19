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

public sealed record AuthTokenResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);
