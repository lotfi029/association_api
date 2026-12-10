using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BuildingBlocks.Web.Results;

/// <summary>
/// NOAPP (owner, 2026-12-10): every approval step was removed from the app. A route that only approved or rejected
/// answers 410 with the route that now finishes the record in one step, for one release, so an older client gets a
/// clear answer instead of a 404.
/// </summary>
public static class ApprovalGone
{
    public static IResult Result(string replacedBy) => Microsoft.AspNetCore.Http.Results.Json(
        new
        {
            type = "https://tools.ietf.org/html/rfc9110#section-15.5.11",
            title = "Approval.RouteGone",
            status = StatusCodes.Status410Gone,
            detail = "أُزيلت خطوة الاعتماد - يُنهى السجل بخطوة واحدة.",
            replacedBy,
        },
        statusCode: StatusCodes.Status410Gone);

    /// <summary>Maps <paramref name="pattern"/> for POST and PUT to the 410 answer (authenticated callers only).</summary>
    public static void Map(IEndpointRouteBuilder group, string pattern, string replacedBy) =>
        group.MapMethods(pattern, ["POST", "PUT"], () => Result(replacedBy)).RequireAuthorization().ExcludeFromDescription();

    /// <summary>Maps a removed read (GET) to the 410 answer.</summary>
    public static void MapGet(IEndpointRouteBuilder group, string pattern, string replacedBy) =>
        group.MapGet(pattern, () => Result(replacedBy)).RequireAuthorization().ExcludeFromDescription();
}
