namespace Api.Authentication;

/// <summary>
/// SEC-1/A2/R3. The reason <c>OnTokenValidated</c> (<c>DI.cs</c>) rejected an otherwise
/// signature-valid, unexpired token: the subject no longer resolves to an employee, the token's
/// <c>security_stamp</c> claim no longer matches the live one, or a forced password change is
/// outstanding on a route other than <c>POST /api/auth/change-password</c> and
/// <c>GET /api/auth/password-rules</c>. <c>OnChallenge</c> maps this to <c>401</c> and echoes
/// <see cref="Exception.Message"/> as the <c>WWW-Authenticate</c> <c>error_description</c> - distinct from
/// <see cref="TokenSessionUnavailableException"/>, which is not the token's fault.
/// </summary>
internal sealed class TokenRevalidationFailedException(string reason) : Exception(reason);

/// <summary>
/// SEC-1/A2/R3. The per-request revalidation read (<c>ITokenSessionValidator.GetAsync</c>) itself
/// threw - a transient database error, not a judgement about the token. <c>OnChallenge</c> maps
/// this to <c>503</c>, never <c>401</c>: failing closed with <c>401</c> here would make every
/// authenticated client discard its still-valid token as soon as one database blip occurred,
/// turning a transient outage into a mass forced re-login (a login storm against a database that
/// is already struggling) instead of a retry. A client retries a <c>503</c>; it re-authenticates
/// on a <c>401</c> - that is the whole reason this is a distinct type rather than falling through
/// to the same 401 path.
/// </summary>
internal sealed class TokenSessionUnavailableException(Exception inner)
    : Exception("Token session validation is temporarily unavailable.", inner);
