using BuildingBlocks.Web.Localization;
using Microsoft.AspNetCore.Http;
using SharedKernel;

namespace BuildingBlocks.Web.Results;

/// <summary>
/// Every module's endpoints turn a <see cref="Result"/>/<see cref="Result{TValue}"/> into an
/// <see cref="IResult"/> here - ported from dms-modular's own file of the same name, with one
/// addition: <see cref="ToProblem"/> resolves <c>Error.Code</c> against <see cref="ErrorMessages"/>
/// before falling back to <c>Error.Description</c>, which is this project's Arabic-first
/// divergence (CLAUDE.md: "`Error.Code` is a resource key resolved at the API boundary against
/// `Accept-Language`, defaulting to `ar`") - dms-modular has no equivalent, since it has no
/// localization at all.
/// </summary>
public static class ResultHttpExtensions
{
    public static TOut Match<TOut>(this Result result, Func<TOut> onSuccess, Func<Result, TOut> onFailure) =>
        result.IsSuccess ? onSuccess() : onFailure(result);

    public static TOut Match<TIn, TOut>(
        this Result<TIn> result, Func<TIn, TOut> onSuccess, Func<Result<TIn>, TOut> onFailure) =>
        result.IsSuccess ? onSuccess(result.Value!) : onFailure(result);

    public static IResult ToProblem(this Result result)
    {
        if (result.IsSuccess)
        {
            throw new InvalidOperationException("Cannot convert a successful result to a problem.");
        }

        Dictionary<string, object?> errors = result.Error is ValidationError validationError
            ? validationError.Errors
                .GroupBy(e => e.Code)
                .ToDictionary(g => g.Key, object? (g) => g.Select(e => Localize(e.Code, e.Description)).ToList())
            : new Dictionary<string, object?>
            {
                [result.Error.Code] = new List<string> { Localize(result.Error.Code, result.Error.Description) },
            };

        if (result.Error.Args is { Count: > 0 })
        {
            errors[result.Error.Code] = new List<string> { Localize(result.Error) };
        }

        Dictionary<string, object?> extensions = new() { ["errors"] = errors };
        foreach ((string key, object? value) in result.Error.Extensions ?? new Dictionary<string, object?>())
        {
            extensions[key] = value;
        }

        // KXF-6 (P6): the error's Args as machine data, appended last and only when there are any - the raw strings the
        // handler set (numbers, dates, keys; some older errors pass ids), never localized. The web reads values it knows
        // (e.g. a reduce range) and never renders this array; `detail` stays the one display text.
        if (result.Error.Args is { Count: > 0 } args)
        {
            extensions["args"] = args;
        }

        return Microsoft.AspNetCore.Http.Results.Problem(
            statusCode: result.Error.Status ?? StatusCodes.Status400BadRequest,
            title: result.Error.Code,
            detail: Localize(result.Error),
            extensions: extensions);
    }

    /// <summary>KS-A: <see cref="Localize(string, string)"/>, then - when the error carries
    /// <see cref="Error.Args"/> - each argument is localized as its own resource key and formatted
    /// into the template (a template with no placeholders is returned unchanged).</summary>
    /// <summary>INV3-W6: the localized sentence for <paramref name="error"/> - exactly ProblemDetails.detail - for a read
    /// that reports errors inside a 200 body (the document preview's problems).</summary>
    public static string LocalizedMessage(this Error error) => Localize(error);

    private static string Localize(Error error)
    {
        string text = Localize(error.Code, error.Description);
        if (error.Args is not { Count: > 0 } args)
        {
            return text;
        }

        // BS-A6: an ISO date argument (yyyy-MM-dd) reads as dd/MM/yyyy in the detail; the "args" member keeps it ISO.
        object[] values = [.. args.Select(a => (object)(ErrorMessages.TryGet(a) ?? DisplayDate(a) ?? a))];
        try
        {
            return string.Format(System.Globalization.CultureInfo.CurrentCulture, text, values);
        }
        catch (FormatException)
        {
            return text;
        }
    }

    private static string? DisplayDate(string arg) =>
        DateOnly.TryParseExact(arg, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateOnly d)
            ? Csv.CsvFormat.Date(d)
            : null;

    /// <summary>Localized text for <paramref name="code"/> if a resource entry exists for the
    /// current request's negotiated culture (or the Arabic neutral fallback); otherwise the
    /// developer-facing <paramref name="fallback"/> the <see cref="Error"/> already carries.</summary>
    private static string Localize(string code, string fallback) => ErrorMessages.TryGet(code) ?? fallback;
}
