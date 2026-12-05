using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Ordering;
using Inventory.Contracts.Warehouses;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>D12: warehouse categories. Reads use <c>Warehouses.View</c>, every change <c>Warehouses.Update</c> - no new
/// permission (plan).</summary>
internal sealed class WarehouseCategoryEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder categories = app.MapGroup("/api/inventory/warehouse-categories").WithTags("Inventory.Warehouses");

        categories.MapGet("/", async (
            IQueryHandler<GetWarehouseCategoriesQuery, IReadOnlyList<WarehouseCategorySummary>> handler, CancellationToken ct,
            bool includeInactive = false) =>
            (await handler.HandleAsync(new GetWarehouseCategoriesQuery(includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Warehouses.View);

        categories.MapPost("/", async (
            CreateWarehouseCategoryCommand command, ICommandHandler<CreateWarehouseCategoryCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(
                id => Results.Created($"/api/inventory/warehouse-categories/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Warehouses.Update);

        categories.MapPut("/reorder", async (IReadOnlyList<ReorderItem> items, ICommandHandler<ReorderLookupCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReorderLookupCommand("WarehouseCategories", null, items), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Warehouses.Update);

        categories.MapPut("/{id:guid}", async (
            Guid id, UpdateCategoryRequest request, ICommandHandler<UpdateWarehouseCategoryCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateWarehouseCategoryCommand(id, request.NameAr, request.OutsideMainStock, request.Notes), ct))
                .Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Warehouses.Update);

        categories.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetWarehouseCategoryActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetWarehouseCategoryActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Warehouses.Update);
    }

    private sealed record UpdateCategoryRequest(string NameAr, bool OutsideMainStock, string? Notes);

    private sealed record SetActiveRequest(bool IsActive);
}
