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
/// <para>
/// <b>INV-FIX-7/R8:</b> M6 only ever mapped a 23505 WRAPPED in <see cref="DbUpdateException"/> - the
/// shape EF Core's own <c>SaveChangesAsync</c> throws. Raw SQL (<c>db.Database.ExecuteSqlInterpolatedAsync</c>,
/// <c>SqlQuery</c>) and <c>ExecuteUpdateAsync</c>/<c>ExecuteDeleteAsync</c> throw a BARE
/// <see cref="PostgresException"/> instead - invisible to the old pattern, and confirmed reachable
/// now that confirms take <c>FOR UPDATE</c>/advisory locks in varying line order (deadlock, 40P01)
/// and READ COMMITTED-adjacent code paths can hit a serialization failure (40001). All three SQLSTATEs,
/// bare OR wrapped, now map to 409 - deadlock/serialization under a distinct code
/// (<c>Concurrency.Conflict</c>) from the unique-violation/optimistic-concurrency case, since the
/// right client response to "retry, something else is contending for the same row" differs from
/// "the exact row/version you tried to write no longer matches".
/// </para>
/// </summary>
internal sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    private static readonly HashSet<string> ConcurrencySqlStates = ["40P01", "40001"];

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        string? sqlState = GetPostgresSqlState(exception);
        bool isDeadlockOrSerialization = sqlState is not null && ConcurrencySqlStates.Contains(sqlState);
        bool isConcurrencyConflict = exception is DbUpdateConcurrencyException || sqlState is "23505" || isDeadlockOrSerialization;

        // RV6 (HR-M6): a foreign-key violation (23503) - a referenced row that doesn't exist - is the caller's problem, not a
        // server fault: 409 with its own code, never confused with Concurrency.Conflict. Handlers should check references
        // themselves (HR's EmployeeReferenceRules); this is the backstop.
        bool isMissingReference = sqlState is "23503";

        // RVF-LOW (A1): a request body that doesn't match its contract (a number where a whole number is expected, a
        // string where an object is) reaches an endpoint that deserializes a raw JsonElement itself as a JsonException -
        // the caller's mistake, never a server fault: 400 with its own code.
        bool isInvalidBody = exception is System.Text.Json.JsonException;

        if (isConcurrencyConflict || isMissingReference || isInvalidBody)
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
            _ when isConcurrencyConflict => StatusCodes.Status409Conflict,
            _ when isMissingReference => StatusCodes.Status409Conflict,
            _ when isInvalidBody => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status500InternalServerError,
        };

        httpContext.Response.StatusCode = statusCode;

        // INV-FIX-7/R8: a deadlock or serialization failure gets its own code - the client's
        // correct action ("retry the whole operation, something else is contending for the same
        // rows") differs from a unique-violation/optimistic-concurrency 409 ("the thing you tried
        // to write already changed"), even though both are 409s.
        // J (D-7): a display order taken in the final state of a transaction is caught by its DEFERRABLE unique constraint at
        // COMMIT - after the handler returned. Matched by constraint name (never by message), so it reads like the handler's
        // own pre-check.
        bool isSortOrderTaken = sqlState is "23505" && GetConstraintName(exception) is { } constraint
            && constraint.StartsWith("UX_SortOrder_", StringComparison.Ordinal);
        string? errorCode = isDeadlockOrSerialization ? "Concurrency.Conflict"
            : isSortOrderTaken ? "Lookup.SortOrderTaken"
            : sqlState is "23505" && GetConstraintName(exception) is "UX_UnitsOfMeasure_NameNormalized" ? "UnitOfMeasure.NameTaken"
            : isMissingReference ? "Database.ReferenceNotFound"
            : isInvalidBody ? "Request.InvalidBody"
            : null;

        await httpContext.Response.WriteAsJsonAsync(
            new ProblemDetails
            {
                Status = statusCode,
                Title = errorCode ?? statusCode switch
                {
                    StatusCodes.Status500InternalServerError => "Server Error",
                    StatusCodes.Status401Unauthorized => "Unauthorized",
                    StatusCodes.Status409Conflict => "Conflict",
                    _ => "Bad Request",
                },
                Type = "https://tools.ietf.org/html/rfc7231#section-6.6.1",
                Detail = errorCode is null ? null
                    : BuildingBlocks.Web.Localization.ErrorMessages.TryGet(isSortOrderTaken ? "Lookup.SortOrderConflict" : errorCode),
            },
            cancellationToken);

        return true;
    }

    /// <summary>The Postgres SQLSTATE, whether the exception is a bare <see cref="PostgresException"/>
    /// (raw SQL, <c>ExecuteUpdateAsync</c>/<c>ExecuteDeleteAsync</c>) or one wrapped in
    /// <see cref="DbUpdateException"/> (a tracked <c>SaveChangesAsync</c>) - <c>null</c> for anything
    /// else.</summary>
    private static string? GetConstraintName(Exception exception) => exception switch
    {
        PostgresException postgres => postgres.ConstraintName,
        DbUpdateException { InnerException: PostgresException postgres } => postgres.ConstraintName,
        _ => null,
    };

    private static string? GetPostgresSqlState(Exception exception) => exception switch
    {
        PostgresException postgres => postgres.SqlState,
        DbUpdateException { InnerException: PostgresException postgres } => postgres.SqlState,
        _ => null,
    };
}
