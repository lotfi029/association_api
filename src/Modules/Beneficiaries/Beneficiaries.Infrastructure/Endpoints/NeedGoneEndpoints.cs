using BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>NWF (04): the need-line routes are gone - one need is one item now. For one release every path below answers
/// <b>410 Gone</b> <c>Need.RouteGone</c> (the <see cref="BeneficiariesGoneEndpoints"/> shape), then the routes disappear. Any
/// authenticated caller gets the answer: the route grants nothing. <c>/need-links</c> read the lending links of need lines
/// (LR); a lending names its need directly from N2.</summary>
internal sealed class NeedGoneEndpoints : IEndpoint
{
    public const string Title = "Need.RouteGone";
    public const string Detail = "تغيّر نظام الاحتياجات؛ حدّث الصفحة.";

    internal static readonly string[] Gone =
    [
        "/api/families/{id:guid}/need-lines",
        "/api/families/{id:guid}/lendings/need-links",
        "/api/need-lines",
        "/api/need-lines/{**rest}",
    ];

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        foreach (string pattern in Gone)
        {
            app.Map(pattern, () => Results.Json(
                new
                {
                    type = "https://tools.ietf.org/html/rfc9110#section-15.5.11",
                    title = Title,
                    status = StatusCodes.Status410Gone,
                    detail = Detail,
                    replacedBy = "/api/needs",
                },
                statusCode: StatusCodes.Status410Gone))
                .RequireAuthorization()
                .ExcludeFromDescription();
        }
    }
}
