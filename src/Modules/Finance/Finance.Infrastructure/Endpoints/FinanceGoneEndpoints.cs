using BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Finance.Infrastructure.Endpoints;

/// <summary>
/// The routes of the simple entries and the party accounts answer <b>410 Gone</b> with <c>replacedBy</c>, on every method, for the
/// tabs opened before they were removed (association_docs#224, #225). Any authenticated caller gets the answer (bare
/// <c>RequireAuthorization</c>): the route itself grants nothing.
/// </summary>
internal sealed class FinanceGoneEndpoints : IEndpoint
{
    /// <summary>(pattern, replacedBy). A <c>{**rest}</c> pattern retires a whole old prefix.</summary>
    internal static readonly (string Pattern, string ReplacedBy)[] Gone =
    [
        ("/api/finance/entries", "/api/finance/transactions (a loan's write-off: /api/finance/loans/{id}/write-off)"),
        ("/api/finance/entries/{**rest}", "/api/finance/transactions (a loan's write-off: /api/finance/loans/{id}/write-off)"),
        ("/api/finance/party-accounts", "/api/finance/families/{id}/payments, /api/finance/sponsors/{id}/money"),
        ("/api/finance/party-accounts/{**rest}", "/api/finance/families/{id}/payments, /api/finance/sponsors/{id}/money"),
        ("/api/finance/reports/party-balances", "/api/finance/sponsors/{id}/money"),
        ("/api/finance/reports/association-money", "/api/finance/reports/position"),
    ];

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        foreach ((string pattern, string replacedBy) in Gone)
        {
            app.Map(pattern, () => Results.Problem(
                    statusCode: StatusCodes.Status410Gone,
                    title: "Finance.RouteGone",
                    detail: "هذا المسار أُزيل. استخدم المسار البديل.",
                    extensions: new Dictionary<string, object?> { ["replacedBy"] = replacedBy }))
                .RequireAuthorization()
                .ExcludeFromDescription();
        }
    }
}
