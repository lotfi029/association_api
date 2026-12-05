using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Warehouses;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>N2. Warehouse CRUD. KL-A6: the keeper routes answer 410.</summary>
internal sealed class WarehouseEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder warehouses = app.MapGroup("/api/inventory/warehouses").WithTags("Inventory.Warehouses");

        warehouses.MapGet("/", async (
            IQueryHandler<GetWarehousesQuery, IReadOnlyList<WarehouseSummary>> handler, CancellationToken ct, bool includeInactive = false,
            string? kind = null, Guid? categoryId = null) =>
        {
            Result<IReadOnlyList<WarehouseSummary>> result = await handler.HandleAsync(new GetWarehousesQuery(includeInactive, kind, categoryId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Warehouses.View);

        // B1 (G3): "which warehouse is mine" - bare .RequireAuthorization(), no specific
        // permission, matching Hr's own GetMyProfile precedent for a self-service read. Mapped
        // before "/{id:guid}" in this file only for readability; the :guid route constraint means
        // "mine" can never be captured by that route regardless of declaration order.
        warehouses.MapGet("/mine", async (
            IQueryHandler<GetMyWarehouseScopeQuery, MyWarehouseScope> handler, CancellationToken ct, string? kind = null) =>
        {
            Result<MyWarehouseScope> result = await handler.HandleAsync(new GetMyWarehouseScopeQuery(kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAuthorization();

        warehouses.MapPost("/", async (
            CreateWarehouseCommand command, ICommandHandler<CreateWarehouseCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/warehouses/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Warehouses.Create);

        warehouses.MapPut("/{id:guid}", async (
            Guid id, UpdateWarehouseRequest request, ICommandHandler<UpdateWarehouseCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new UpdateWarehouseCommand(id, request.Code, request.NameAr, request.WarehouseType, request.Address, request.Notes, request.CategoryId, request.FundId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Warehouses.Update);

        warehouses.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetWarehouseActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetWarehouseActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Warehouses.ChangeStatus);

        // KL-A6 (2026-12-05): warehouse keepers removed - every holder of an inventory permission manages every warehouse.
        warehouses.MapGet("/keeper-candidates", KeepersGone).RequireAuthorization().ExcludeFromDescription();
        warehouses.MapGet("/{id:guid}/keepers", KeepersGone).RequireAuthorization().ExcludeFromDescription();
        warehouses.MapPost("/{id:guid}/keepers", KeepersGone).RequireAuthorization().ExcludeFromDescription();
        warehouses.MapDelete("/{id:guid}/keepers/{employeeId:guid}", KeepersGone).RequireAuthorization().ExcludeFromDescription();
    }

    private static IResult KeepersGone() => Results.Json(
        new
        {
            type = "https://tools.ietf.org/html/rfc9110#section-15.5.11",
            title = "Warehouse.KeepersGone",
            status = StatusCodes.Status410Gone,
            detail = "أُزيل أمناء المخازن - كل من يملك صلاحية في المخزون يدير جميع المخازن.",
        },
        statusCode: StatusCodes.Status410Gone);

    private sealed record UpdateWarehouseRequest(
        string? Code, string NameAr, string WarehouseType, string? Address, string? Notes, Guid CategoryId, Guid? FundId = null);

    private sealed record SetActiveRequest(bool IsActive);
}
