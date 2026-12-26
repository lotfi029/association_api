using SharedKernel;

namespace Kitchen.Domain.Errors;

/// <summary>The refusals of the <c>Idempotency-Key</c> header.</summary>
internal static class RequestKeyErrors
{
    public static readonly Error Invalid = Error.BadRequest("Kitchen.RequestKeyInvalid", "The Idempotency-Key header must be a UUID.");

    /// <summary>The key was used by another employee, for another step or with other content. Never says which.</summary>
    public static readonly Error AlreadySaved = Error.Conflict(
        "Kitchen.RequestAlreadySaved", "This request was saved before and was not repeated. Check the records, then send a new request if you want one.");
}
