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

/// <summary>K2. Kitchen CRUD plus staff assign/remove - deliberately unscoped (K0 disagreement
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

        // B1: the assign-staff screen's own candidate picker (search, not the staff-of-one-kitchen
        // read below). Gated identically to the write side, matching Inventory's own
        // keeper-candidates precedent.
        kitchens.MapGet("/staff-candidates", async (
            IQueryHandler<GetKitchenStaffCandidatesQuery, IReadOnlyList<EmployeeLookupItem>> handler, CancellationToken ct,
            string? search = null, int take = 20) =>
        {
            Result<IReadOnlyList<EmployeeLookupItem>> result = await handler.HandleAsync(new GetKitchenStaffCandidatesQuery(search, take), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.AssignStaff);

        kitchens.MapPost("/", async (
            CreateKitchenCommand command, ICommandHandler<CreateKitchenCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/kitchens/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.Create);

        kitchens.MapPut("/{id:guid}", async (
            Guid id, UpdateKitchenRequest request, ICommandHandler<UpdateKitchenCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateKitchenCommand(id, request.NameAr, request.NameEn, request.Location), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.Update);

        kitchens.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetKitchenActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetKitchenActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.ChangeStatus);

        kitchens.MapGet("/{id:guid}/staff", async (
            Guid id, IQueryHandler<GetKitchenStaffQuery, IReadOnlyList<KitchenStaffItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<KitchenStaffItem>> result = await handler.HandleAsync(new GetKitchenStaffQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.AssignStaff);

        kitchens.MapPost("/{id:guid}/staff", async (
            Guid id, AssignStaffRequest request, ICommandHandler<AssignKitchenStaffCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new AssignKitchenStaffCommand(id, request.EmployeeId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.AssignStaff);

        kitchens.MapDelete("/{id:guid}/staff/{employeeId:guid}", async (
            Guid id, Guid employeeId, ICommandHandler<RemoveKitchenStaffCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveKitchenStaffCommand(id, employeeId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.AssignStaff);
    }

    private sealed record UpdateKitchenRequest(string NameAr, string? NameEn, string? Location);

    private sealed record SetActiveRequest(bool IsActive);

    private sealed record AssignStaffRequest(Guid EmployeeId);
}
