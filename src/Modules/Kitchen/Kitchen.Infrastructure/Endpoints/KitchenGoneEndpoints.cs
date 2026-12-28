using BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>
/// KV2-K2 (plan §C.6): every kitchen route KV2 removed answers <b>410 Gone</b> with <c>replacedBy</c> until the kitchen web
/// plan lands. One table - the KZ run report lists it as the web plan's input. A route that comes back at the SAME path in a
/// later phase (production-requests K6, extras K6, the season report K10) is removed from <see cref="Gone"/> in that phase.
/// Any authenticated caller gets the answer (bare <c>RequireAuthorization</c>): the route itself grants nothing.
/// </summary>
internal sealed class KitchenGoneEndpoints : IEndpoint
{
    /// <summary>(pattern, replacedBy). A <c>{**rest}</c> pattern retires a whole old prefix (every method).</summary>
    internal static readonly (string Pattern, string ReplacedBy)[] Gone =
    [
        ("/api/meals", "/api/kitchen/meals"),
        ("/api/meals/{**rest}", "/api/kitchen/meals (recipes: /api/kitchen/meals/{id}/recipe-versions)"),
        ("/api/meal-batches", "/api/kitchen/meal-batches"),
        ("/api/meal-batches/{**rest}", "/api/kitchen/meal-batches"),
        ("/api/meal-distributions", "/api/kitchen/meal-distributions"),
        ("/api/meal-distributions/{**rest}", "/api/kitchen/meal-distributions"),
        ("/api/meal-waste", "/api/kitchen/meal-waste"),
        ("/api/meal-waste/{**rest}", "/api/kitchen/meal-waste"),
        ("/api/material-requests", "/api/kitchen/material-requests"),
        ("/api/material-requests/{**rest}", "/api/kitchen/material-requests"),
        ("/api/material-returns", "/api/kitchen/returns"),
        ("/api/material-returns/{**rest}", "/api/kitchen/returns"),
        ("/api/material-write-offs", "/api/kitchen/write-offs"),
        ("/api/material-write-offs/{**rest}", "/api/kitchen/write-offs"),
        ("/api/kitchen-deliveries", "/api/kitchen/transfers/{docId}/receive"),
        ("/api/kitchen-deliveries/{**rest}", "/api/kitchen/transfers/{docId}/receive"),
        ("/api/production-plans", "/api/kitchen/production-lines"),
        ("/api/production-plans/{**rest}", "/api/kitchen/production-lines"),
        ("/api/production-orders", "/api/kitchen/production-lines"),
        ("/api/production-orders/{**rest}", "/api/kitchen/production-lines (runs: /api/kitchen/production-runs; card: /api/kitchen/production-lines/{id}/card)"),
        ("/api/kitchen-reports/{**rest}", "/api/kitchen/reports"),
        ("/api/kitchen-dashboard", "/api/kitchen/home"),
        // REVIEW-2026-12 (M2): the old dashboard read had no caller; the home and the reports page carry its figures.
        ("/api/kitchen/reports/dashboard", "/api/kitchen/reports/overview"),
        ("/api/kitchen/stock", "/api/kitchen/store"),
        ("/api/kitchen/sponsors/{supplierId}/summary", "/api/kitchen/reports/sponsors/{supplierId}"),
        ("/api/kitchen/meals/{id}/availability", "/api/kitchen/production-lines/{id}/supply-plan"),
        ("/api/kitchen/reports/meals-by-sponsor", "/api/kitchen/reports/sponsors/{supplierId}"),
        ("/api/kitchen/reports/production/{orderId}", "/api/kitchen/production-lines/{id}/card"),
        ("/api/kitchen/reports/production/{orderId}/csv", "/api/kitchen/production-lines/{id}/card"),
        ("/api/kitchen/reports/production-plan/{planId}", "/api/kitchen/production-lines"),
        // KPW (2026-12-02): planning was removed - production runs from requests without a plan.
        ("/api/kitchen/schedule", "/api/kitchen/production-lines"),
        ("/api/kitchen/meal-plans", "/api/kitchen/production-lines"),
        ("/api/kitchen/meal-plans/{**rest}", "/api/kitchen/production-lines"),
        ("/api/kitchen/operational-plans", "/api/kitchen/production-lines"),
        ("/api/kitchen/operational-plans/{**rest}", "/api/kitchen/production-lines"),
        ("/api/kitchen/reports/missed", "/api/kitchen/reports"),
        ("/api/kitchen/reports/planning-history", "/api/kitchen/reports"),
        ("/api/kitchen/production-lines/{id}/plan", "/api/kitchen/production-lines/{id}"),
        ("/api/kitchen/dev/jobs/plan-end", "/api/kitchen/production-lines"),
        ("/api/kitchen/plan-suggestions", "/api/kitchen/production-lines"),
        ("/api/kitchen/production-lines/{id}/close-out", "/api/kitchen/production-lines/{id}/finish"),
        ("/api/kitchen/production-lines/{id}/close-short", "/api/kitchen/production-lines/{id}/finish"),
        ("/api/kitchen/lookups/production-meals", "/api/kitchen/production-lines"),
        // association_docs#220: no page asks for a fund; Finance picks the one that serves the kitchen.
        ("/api/kitchen/lookups/funds", "/api/finance/funds"),
        // PNK (owner, 2026-12-04): kitchens, seasons and production requests were removed - a production line stands alone and
        // picks its own warehouse; reports take a date range (D15).
        ("/api/kitchens", "/api/kitchen/production-lines"),
        ("/api/kitchens/{**rest}", "/api/kitchen/production-lines"),
        ("/api/kitchen/seasons", "/api/kitchen/reports/production"),
        ("/api/kitchen/seasons/{**rest}", "/api/kitchen/reports/production"),
        ("/api/kitchen/reports/season/{**rest}", "/api/kitchen/reports/production"),
        ("/api/kitchen/production-requests", "/api/kitchen/production-lines"),
        ("/api/kitchen/production-requests/{**rest}", "/api/kitchen/production-lines"),
        ("/api/kitchen/production-lines/{id}/request-materials", "/api/kitchen/production-lines/{id}/purchase-order"),
        ("/api/kitchen/fund", "/api/finance/reports/kitchen"),
        ("/api/kitchen/staff-dashboard", "/api/kitchen/production-lines"),
        ("/api/kitchen/staff/by-employee/{employeeId}", "/api/kitchen/production-lines"),
        // KL (owner, 2026-12-05): an extra never needs approval - it is added, edited or removed on its line.
        ("/api/kitchen/extras/badge", "/api/kitchen/extras"),
        ("/api/kitchen/extras/{id}/approve", "/api/kitchen/extras/{id}"),
        ("/api/kitchen/extras/{id}/reject", "/api/kitchen/extras/{id}/cancel"),
        // KLF (2026-12-09): distribution destinations removed - a meal goes to families, sponsors or general («عام»).
        ("/api/kitchen/destinations", "/api/kitchen/meal-distributions"),
        ("/api/kitchen/destinations/{**rest}", "/api/kitchen/meal-distributions"),
    ];

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        foreach ((string pattern, string replacedBy) in Gone)
        {
            app.Map(pattern, () => GoneResult(replacedBy))
                .RequireAuthorization()
                .ExcludeFromDescription();
        }
    }

    /// <summary>The 410 answer - also used for a single method of a path whose other methods stay (POST production-runs).</summary>
    internal static IResult GoneResult(string replacedBy) => Results.Json(
        new
        {
            type = "https://tools.ietf.org/html/rfc9110#section-15.5.11",
            title = "Kitchen.RouteGone",
            status = StatusCodes.Status410Gone,
            detail = "هذا المسار أُزيل في إصدار المطبخ الجديد - استخدم المسار البديل.",
            replacedBy,
        },
        statusCode: StatusCodes.Status410Gone);
}
