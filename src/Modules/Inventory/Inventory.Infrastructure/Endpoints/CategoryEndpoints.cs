using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.ItemGroups;
using Inventory.Contracts.Ordering;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

internal sealed class CategoryEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder categories = app.MapGroup("/api/inventory/item-groups").WithTags("Inventory.ItemGroups");

        categories.MapGet("/", async (
            IQueryHandler<GetItemGroupsQuery, IReadOnlyList<ItemGroupSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<ItemGroupSummary>> result = await handler.HandleAsync(new GetItemGroupsQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Categories.View);

        categories.MapPost("/", async (
            CreateItemGroupCommand command, ICommandHandler<CreateItemGroupCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/item-groups/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Categories.Create);

        categories.MapPut("/{id:guid}", async (
            Guid id, UpdateCategoryRequest request, ICommandHandler<UpdateItemGroupCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateItemGroupCommand(id, request.NameAr, request.ParentId, request.SortOrder), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Categories.Update);

        categories.MapPut("/reorder", async (IReadOnlyList<ReorderItem> items, ICommandHandler<ReorderLookupCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReorderLookupCommand("ItemGroups", null, items), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Categories.Update);

        categories.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetItemGroupActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetItemGroupActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Categories.Update);
    }

    private sealed record UpdateCategoryRequest(string NameAr, Guid? ParentId, int? SortOrder = null);

    private sealed record SetActiveRequest(bool IsActive);
}
