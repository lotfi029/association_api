using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Lookups;
using Inventory.Contracts.Warehouses;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>N2. Warehouse CRUD plus keeper assign/remove - the security session's own real
/// endpoints, proving <c>ApplyWarehouseScope</c>/<c>EnsureWarehouseInScopeAsync</c> against live
/// data rather than only against unit-shaped reasoning.</summary>
internal sealed class WarehouseEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder warehouses = app.MapGroup("/api/inventory/warehouses").WithTags("Inventory.Warehouses");

        warehouses.MapGet("/", async (
            IQueryHandler<GetWarehousesQuery, IReadOnlyList<WarehouseSummary>> handler, CancellationToken ct, bool includeInactive = false,
            string? kind = null, Guid? kitchenId = null) =>
        {
            Result<IReadOnlyList<WarehouseSummary>> result = await handler.HandleAsync(new GetWarehousesQuery(includeInactive, kind, kitchenId), ct);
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

        // B1: the assign-keeper screen's own candidate picker (search, not the keepers-of-one-
        // warehouse read below). Gated identically to the write side, matching this file's own
        // existing picker-gating precedent.
        warehouses.MapGet("/keeper-candidates", async (
            IQueryHandler<GetWarehouseKeeperCandidatesQuery, IReadOnlyList<EmployeeLookupItem>> handler, CancellationToken ct,
            string? search = null, int take = 20) =>
        {
            Result<IReadOnlyList<EmployeeLookupItem>> result = await handler.HandleAsync(new GetWarehouseKeeperCandidatesQuery(search, take), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Warehouses.AssignKeeper);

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
                new UpdateWarehouseCommand(id, request.Code, request.NameAr, request.WarehouseType, request.Address, request.Notes, request.KitchenId, request.FundId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Warehouses.Update);

        warehouses.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetWarehouseActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetWarehouseActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Warehouses.ChangeStatus);

        warehouses.MapGet("/{id:guid}/keepers", async (
            Guid id, IQueryHandler<GetWarehouseKeepersQuery, IReadOnlyList<WarehouseKeeperItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<WarehouseKeeperItem>> result = await handler.HandleAsync(new GetWarehouseKeepersQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Warehouses.AssignKeeper);

        warehouses.MapPost("/{id:guid}/keepers", async (
            Guid id, AssignKeeperRequest request, ICommandHandler<AssignWarehouseKeeperCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new AssignWarehouseKeeperCommand(id, request.EmployeeId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Warehouses.AssignKeeper);

        warehouses.MapDelete("/{id:guid}/keepers/{employeeId:guid}", async (
            Guid id, Guid employeeId, ICommandHandler<RemoveWarehouseKeeperCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveWarehouseKeeperCommand(id, employeeId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Warehouses.AssignKeeper);
    }

    private sealed record UpdateWarehouseRequest(
        string? Code, string NameAr, string WarehouseType, string? Address, string? Notes, Guid? KitchenId = null, Guid? FundId = null);

    private sealed record SetActiveRequest(bool IsActive);

    private sealed record AssignKeeperRequest(Guid EmployeeId);
}
