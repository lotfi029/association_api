using Kitchen.Domain.Errors;
using Microsoft.AspNetCore.Http;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>The optional <c>Idempotency-Key</c> header: a UUID the web makes once per window, so that a repeated request does its
/// step once (<see cref="Access.KitchenRequestOnce"/>).</summary>
internal static class RequestKeyHeader
{
    public const string Name = "Idempotency-Key";

    /// <summary>Sends the command with the header's key: null when the header is absent or empty, 400 when it is not a UUID.
    /// The header is the key's only source, so a caller sets it over whatever the body carried.</summary>
    public static Task<Result<TAnswer>> SendAsync<TAnswer>(HttpRequest http, Func<Guid?, Task<Result<TAnswer>>> send)
    {
        string? text = http.Headers[Name];
        if (string.IsNullOrWhiteSpace(text))
        {
            return send(null);
        }

        return Guid.TryParseExact(text.Trim(), "D", out Guid key) && key != Guid.Empty
            ? send(key)
            : Task.FromResult(Result.Failure<TAnswer>(RequestKeyErrors.Invalid));
    }
}
