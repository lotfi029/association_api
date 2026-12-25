using BuildingBlocks.Web;
using BuildingBlocks.Web.Localization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Hr.Infrastructure.Endpoints;

/// <summary>OP-122: the logo is fixed, so the routes that read, uploaded and reset one are gone. Every method answers
/// <b>410 Gone</b> <c>Organization.RouteGone</c>, the <c>NeedGoneEndpoints</c> shape with two differences: there is no
/// <c>replacedBy</c>, because nothing replaces them, and the text follows the caller's language. Any authenticated caller gets
/// the answer: the route grants nothing.</summary>
internal sealed class OrganizationLogoGoneEndpoints : IEndpoint
{
    public const string Title = "Organization.RouteGone";
    public const string Detail = "شعار الجمعية ثابت ولم يعد رفعه أو تغييره متاحًا؛ حدّث الصفحة.";

    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.Map("/api/organization/letterhead/logo", () => Results.Json(
            new
            {
                type = "https://tools.ietf.org/html/rfc9110#section-15.5.11",
                title = Title,
                status = StatusCodes.Status410Gone,
                detail = ErrorMessages.TryGet(Title) ?? Detail,
            },
            statusCode: StatusCodes.Status410Gone))
            .RequireAuthorization()
            .ExcludeFromDescription();
}
