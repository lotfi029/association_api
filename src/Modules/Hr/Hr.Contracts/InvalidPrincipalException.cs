namespace Hr.Contracts;

/// <summary>
/// FIX-2 (Part E). Thrown by <see cref="IEmployeeContext.EmployeeId"/>'s implementation when the
/// authenticated principal's user-id claim is missing or not a valid <see cref="Guid"/> - a
/// malformed token that somehow still passed authentication (every real route requires
/// authentication before an <see cref="IEmployeeContext"/> is ever touched), not an expected
/// business failure a handler could return as a <c>Result</c>. Public, unlike the
/// <c>Hr.Infrastructure</c> implementation that throws it, so <c>Api</c>'s
/// <c>GlobalExceptionHandler</c> can map it to a clean 401 without naming any
/// <c>Hr.Infrastructure</c>-internal type - the same "only Hr.Contracts types are public" rule
/// every other cross-boundary signal in this module already follows.
/// </summary>
public sealed class InvalidPrincipalException(string message) : Exception(message);
