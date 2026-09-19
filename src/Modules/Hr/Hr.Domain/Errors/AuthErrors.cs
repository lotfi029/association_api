using SharedKernel;

namespace Hr.Domain.Errors;

/// <summary>FR-LOG-007's rejection reasons, trimmed to what survives the attendance-scope cut:
/// no <c>AttendanceRequired</c> (login is never attendance-gated here).</summary>
internal static class AuthErrors
{
    public static readonly Error InvalidCredentials =
        Error.Unauthorized("Auth.InvalidCredentials", "Invalid username or password.");

    public static readonly Error AccessRevoked =
        Error.Unauthorized("Auth.AccessRevoked", "This account no longer has system access.");

    public static readonly Error AccountLocked =
        Error.Unauthorized("Auth.AccountLocked", "This account is temporarily locked.");

    public static readonly Error EmployeeInactive =
        Error.Unauthorized("Auth.EmployeeInactive", "This employee's status does not permit sign-in.");

    public static readonly Error PasswordExpired =
        Error.Unauthorized("Auth.PasswordExpired", "The password has expired and must be changed.");

    public static readonly Error InvalidRefreshToken =
        Error.Unauthorized("Auth.InvalidRefreshToken", "The refresh token is invalid, expired, or already used.");

    public static readonly Error CurrentPasswordIncorrect =
        Error.BadRequest("Auth.CurrentPasswordIncorrect", "The current password is incorrect.");

    public static readonly Error PasswordReused =
        Error.BadRequest("Auth.PasswordReused", "This password was used too recently; choose a different one.");
}
