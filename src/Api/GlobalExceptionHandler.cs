using Hr.Contracts;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api;

/// <summary>Last-resort net; command/query handlers are expected to catch their own exceptions
/// and return a <c>Result</c> failure (see the doc comment on <c>ICommandHandler</c>). Ported
/// from dms-modular's own file of the same name.
/// <para>
/// <b>INV-FIX-1/M6 (moved forward from its own phase):</b> <see cref="DbUpdateConcurrencyException"/>
/// and a bare (uncaught) Postgres 23505 unique-violation now map to 409, not the generic 500 every
/// other exception still gets. Both were previously indistinguishable from a genuine server fault -
/// a real concern once H9's own header-touch mechanism (this session) makes a concurrency conflict
/// something a normal, expected race can legitimately trigger, not just a bug. A handler that
/// already catches its own 23505 (HR's <c>CreateEmployee</c>/<c>UpdateEmployee</c>/
/// <c>UpdateEmployeeIdentity</c>, C7's own check - see PROGRESS.md) never reaches this handler at
/// all; this is a NET under everything that doesn't, most of Inventory's own <c>xmin</c>-guarded
/// writes included. The exact constraint name is logged (see below), never returned to the
/// client.
/// </para>
/// </summary>
internal sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is DbUpdateConcurrencyException or DbUpdateException { InnerException: PostgresException { SqlState: "23505" } })
        {
            // Logged with the real exception (constraint name and all) for operators; the
            // client-facing body below carries neither.
            logger.LogWarning(exception, "A database conflict was not caught by the handler that triggered it");
        }
        else
        {
            logger.LogError(exception, "An unhandled exception occurred");
        }

        // A multipart body over FormOptions.MultipartBodyLengthLimit (H13's upload hardening)
        // surfaces as Microsoft.AspNetCore.Http.BadHttpRequestException while the framework's own
        // request-delegate form binder is reading the body - before any handler runs, so there is
        // no Result to fail with. That exception type carries the framework's own correct
        // StatusCode (413 for a too-large body); forcing 500 for every exception would override a
        // status the framework had already determined correctly.
        // FIX-2 (Part E): InvalidPrincipalException (IEmployeeContext.EmployeeId on a malformed
        // authenticated principal) maps to 401 for the same reason - a real auth problem, not a
        // server fault. Everything else maps to 500.
        int statusCode = exception switch
        {
            Microsoft.AspNetCore.Http.BadHttpRequestException badHttpRequest => badHttpRequest.StatusCode,
            InvalidPrincipalException => StatusCodes.Status401Unauthorized,
            DbUpdateConcurrencyException => StatusCodes.Status409Conflict,
            DbUpdateException { InnerException: PostgresException { SqlState: "23505" } } => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status500InternalServerError,
        };

        httpContext.Response.StatusCode = statusCode;

        await httpContext.Response.WriteAsJsonAsync(
            new ProblemDetails
            {
                Status = statusCode,
                Title = statusCode switch
                {
                    StatusCodes.Status500InternalServerError => "Server Error",
                    StatusCodes.Status401Unauthorized => "Unauthorized",
                    StatusCodes.Status409Conflict => "Conflict",
                    _ => "Bad Request",
                },
                Type = "https://tools.ietf.org/html/rfc7231#section-6.6.1",
            },
            cancellationToken);

        return true;
    }
}
