using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Departments;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

/// <summary>
/// H10 - 7 operations, not the plan's placeholder 9. Confirmed against Association's real
/// `DepartmentCommands.cs`/`DepartmentService.cs` before writing anything: no self-referencing
/// parent/tree exists anywhere in the source (Department is flat - H1's own entity already
/// reflects this), and there is no "MoveEmployee" operation either (the plan's own text speculated
/// both). `Department` has no `RowVersion`/optimistic-concurrency column in this port (H1 never
/// added one, and no other entity in this module has one either) - Association's own
/// `AssignManagerAsync`/`UpdateAsync`/`SetActiveAsync` take a `RowVersion` and return a
/// `Department.ConcurrencyConflict` on a stale write; this port accepts last-write-wins instead,
/// consistent with everything else built so far.
/// </summary>
internal sealed class DepartmentEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder departments = app.MapGroup("/api/departments").WithTags("Departments");

        departments.MapGet("/", async (
            IQueryHandler<GetDepartmentsQuery, IReadOnlyList<DepartmentSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<DepartmentSummary>> result = await handler.HandleAsync(new GetDepartmentsQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Departments.View);

        departments.MapGet("/lookup", async (
            IQueryHandler<GetDepartmentLookupQuery, IReadOnlyList<DepartmentSummary>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<DepartmentSummary>> result = await handler.HandleAsync(new GetDepartmentLookupQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.View);

        departments.MapGet("/manager-candidates", async (
            IQueryHandler<GetDepartmentManagerCandidatesQuery, IReadOnlyList<EmployeeRef>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<EmployeeRef>> result = await handler.HandleAsync(new GetDepartmentManagerCandidatesQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Departments.AssignManager);

        departments.MapPost("/", async (
            CreateDepartmentCommand command, ICommandHandler<CreateDepartmentCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/departments/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(HrPermissions.Departments.Create);

        departments.MapPut("/{id:guid}", async (
            Guid id, UpdateDepartmentRequest request, ICommandHandler<UpdateDepartmentCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateDepartmentCommand(id, request.Code, request.NameAr, request.NameEn), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Departments.Update);

        departments.MapPut("/{id:guid}/manager", async (
            Guid id, AssignManagerRequest request, ICommandHandler<AssignDepartmentManagerCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new AssignDepartmentManagerCommand(id, request.ManagerId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Departments.AssignManager);

        departments.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetDepartmentActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetDepartmentActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Departments.Update);
    }

    private sealed record UpdateDepartmentRequest(string Code, string NameAr, string? NameEn);

    private sealed record AssignManagerRequest(Guid? ManagerId);

    private sealed record SetActiveRequest(bool IsActive);
}
