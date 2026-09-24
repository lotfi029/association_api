using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Categories;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

internal sealed class CategoryEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder categories = app.MapGroup("/api/inventory/categories").WithTags("Inventory.Categories");

        categories.MapGet("/", async (
            IQueryHandler<GetCategoriesQuery, IReadOnlyList<CategorySummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<CategorySummary>> result = await handler.HandleAsync(new GetCategoriesQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Categories.View);

        categories.MapPost("/", async (
            CreateCategoryCommand command, ICommandHandler<CreateCategoryCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/categories/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Categories.Create);

        categories.MapPut("/{id:guid}", async (
            Guid id, UpdateCategoryRequest request, ICommandHandler<UpdateCategoryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateCategoryCommand(id, request.NameAr, request.NameEn, request.ParentCategoryId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Categories.Update);

        categories.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetCategoryActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetCategoryActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Categories.Update);
    }

    private sealed record UpdateCategoryRequest(string NameAr, string? NameEn, Guid? ParentCategoryId);

    private sealed record SetActiveRequest(bool IsActive);
}
