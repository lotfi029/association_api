using BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>
/// FIX-B1: the FAM-era <c>/api/beneficiaries</c> alias (FC A1 kept it "for one release") is retired. Every path under it - the
/// family list, read, create, update, active, delete, the members, attachments, lookups, restructure and needs routes - answers
/// <b>410 Gone</b> with <c>replacedBy</c> = the canonical <c>/api/families</c> prefix, the <c>KitchenGoneEndpoints</c> shape.
/// Any authenticated caller gets the answer (bare <c>RequireAuthorization</c>): the route itself grants nothing. The web stopped
/// calling the alias at FC W1; the proof scripts were moved to <c>/api/families</c> in the same change.
/// </summary>
internal sealed class BeneficiariesGoneEndpoints : IEndpoint
{
    /// <summary>(pattern, replacedBy). <c>{**rest}</c> retires the whole old prefix (every method).</summary>
    internal static readonly (string Pattern, string ReplacedBy)[] Gone =
    [
        ("/api/beneficiaries", "/api/families"),
        ("/api/beneficiaries/{**rest}", "/api/families"),
    ];

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        foreach ((string pattern, string replacedBy) in Gone)
        {
            app.Map(pattern, () => Results.Json(
                new
                {
                    type = "https://tools.ietf.org/html/rfc9110#section-15.5.11",
                    title = "Families.RouteGone",
                    status = StatusCodes.Status410Gone,
                    detail = "هذا المسار أُزيل - استخدم مسارات الأسر /api/families.",
                    replacedBy,
                },
                statusCode: StatusCodes.Status410Gone))
                .RequireAuthorization()
                .ExcludeFromDescription();
        }
    }
}
