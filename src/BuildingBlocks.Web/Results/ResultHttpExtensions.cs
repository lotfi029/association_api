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

        return Microsoft.AspNetCore.Http.Results.Problem(
            statusCode: result.Error.Status ?? StatusCodes.Status400BadRequest,
            title: result.Error.Code,
            detail: Localize(result.Error.Code, result.Error.Description),
            extensions: new Dictionary<string, object?> { ["errors"] = errors });
    }

    /// <summary>Localized text for <paramref name="code"/> if a resource entry exists for the
    /// current request's negotiated culture (or the Arabic neutral fallback); otherwise the
    /// developer-facing <paramref name="fallback"/> the <see cref="Error"/> already carries.</summary>
    private static string Localize(string code, string fallback) => ErrorMessages.TryGet(code) ?? fallback;
}
