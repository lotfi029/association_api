using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Seasons;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>RD2 (redesign v2, P5): the sponsor profile's «رعاية المطبخ» tab - read only, any Kitchen view among meals,
/// production and seasons (each part of the answer needs its own).</summary>
internal sealed class KitchenSponsorEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGroup("/api/kitchen/sponsors").WithTags("Kitchen.Sponsors")
            .MapGet("/{supplierId:guid}/summary", async (Guid supplierId, IQueryHandler<GetSponsorKitchenSummaryQuery, SponsorKitchenSummary> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetSponsorKitchenSummaryQuery(supplierId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(KitchenPermissions.Meals.View, KitchenPermissions.Production.View, KitchenPermissions.Seasons.View);
}
