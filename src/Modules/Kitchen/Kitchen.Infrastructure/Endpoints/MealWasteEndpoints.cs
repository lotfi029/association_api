using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Waste;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>K8. Manual meal waste - confirmed on create, no Draft state.</summary>
internal sealed class MealWasteEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder waste = app.MapGroup("/api/meal-waste").WithTags("Kitchen.MealWaste");

        waste.MapGet("/", async (
            IQueryHandler<GetMealWasteQuery, IReadOnlyList<MealWasteSummary>> handler, HttpContext http, CancellationToken ct, Guid? kitchenId = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<MealWasteSummary>> result = await handler.HandleAsync(new GetMealWasteQuery(kitchenId, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MealWaste.View);

        waste.MapPost("/", async (
            CreateMealWasteCommand command, ICommandHandler<CreateMealWasteCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/meal-waste/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MealWaste.Create);
    }
}
