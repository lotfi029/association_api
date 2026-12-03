using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Kitchens;
using Kitchen.Contracts.Lookups;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>K2. Kitchen CRUD (KST: the staff routes answer 410) - deliberately unscoped (K0 disagreement
/// 6), mirroring Inventory's own WarehouseEndpoints exactly.</summary>
internal sealed class KitchenEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder kitchens = app.MapGroup("/api/kitchens").WithTags("Kitchen.Kitchens");

        kitchens.MapGet("/", async (
            IQueryHandler<GetKitchensQuery, IReadOnlyList<KitchenSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<KitchenSummary>> result = await handler.HandleAsync(new GetKitchensQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.View);

        // B1 (G3): "which kitchen is mine" - bare .RequireAuthorization(), no specific permission,
        // matching Inventory's own warehouses/mine precedent exactly. Mapped before "/{id:guid}"
        // for readability only; the :guid route constraint means "mine" can never be captured by
        // that route regardless of declaration order.
        kitchens.MapGet("/mine", async (
            IQueryHandler<GetMyKitchenScopeQuery, MyKitchenScope> handler, CancellationToken ct) =>
        {
            Result<MyKitchenScope> result = await handler.HandleAsync(new GetMyKitchenScopeQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAuthorization();

        kitchens.MapPost("/", async (
            CreateKitchenCommand command, ICommandHandler<CreateKitchenCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/kitchens/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.Create);

        kitchens.MapPut("/{id:guid}", async (
            Guid id, UpdateKitchenRequest request, ICommandHandler<UpdateKitchenCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateKitchenCommand(id, request.NameAr, request.Location), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.Update);

        kitchens.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetKitchenActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetKitchenActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.ChangeStatus);
    }

    private sealed record UpdateKitchenRequest(string NameAr, string? Location);

    private sealed record SetActiveRequest(bool IsActive);

}
