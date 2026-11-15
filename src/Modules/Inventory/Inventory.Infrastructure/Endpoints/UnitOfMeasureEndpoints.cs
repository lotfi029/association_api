using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Ordering;
using Inventory.Contracts.Units;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

internal sealed class UnitOfMeasureEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder units = app.MapGroup("/api/inventory/uoms").WithTags("Inventory.Units");

        units.MapGet("/", async (
            IQueryHandler<GetUnitsOfMeasureQuery, IReadOnlyList<UnitOfMeasureSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<UnitOfMeasureSummary>> result = await handler.HandleAsync(new GetUnitsOfMeasureQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
            // UOM: a movement or count line chooses its unit, so whoever writes those reads the unit list too.
        }).RequireAnyPermission(
            InventoryPermissions.Units.View, InventoryPermissions.StockEntries.View, InventoryPermissions.StockCounts.View,
            KitchenPermissions.Meals.View); // KW2: recipe ingredients name their unit.

        units.MapPost("/", async (
            CreateUnitOfMeasureCommand command, ICommandHandler<CreateUnitOfMeasureCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/uoms/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Units.Create);

        units.MapPut("/{id:guid}", async (
            Guid id, UpdateUnitRequest request, ICommandHandler<UpdateUnitOfMeasureCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new UpdateUnitOfMeasureCommand(id, request.NameAr, request.Symbol, request.AllowsFractions, request.SortOrder), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Units.Update);

        units.MapPut("/reorder", async (IReadOnlyList<ReorderItem> items, ICommandHandler<ReorderLookupCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReorderLookupCommand("Units", null, items), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Units.Update);

        units.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetUnitOfMeasureActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetUnitOfMeasureActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Units.Update);
    }

    private sealed record UpdateUnitRequest(string NameAr, string? Symbol, bool AllowsFractions, int? SortOrder = null);

    private sealed record SetActiveRequest(bool IsActive);
}
