using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

/// <summary>
/// H11 - Employee CRUD + directory + my-profile, 6 operations, confirmed against Association's
/// real `EmployeeCommands.cs`/`EmployeeQueries.cs`/`GetMyProfileQuery.cs` before writing anything
/// (this plan's own text has fabricated entire mechanisms before - H8's decorator, H10's
/// Department tree/MoveEmployee - so nothing here was taken on faith). No WorkScheduleId/
/// BiometricId/RequireAttendanceForLogin anywhere - out of scope (schedules/attendance, B1),
/// confirmed absent from H1's own already-built `Employee` entity.
/// </summary>
internal sealed class EmployeeEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder employees = app.MapGroup("/api/employees").WithTags("Employees");

        employees.MapGet("/", async (
            IQueryHandler<GetEmployeesQuery, EmployeeListPage> handler, CancellationToken ct,
            string? searchText = null, Guid? departmentId = null, int? jobTitleId = null, string? status = null,
            bool? hasSystemAccess = null, Guid? roleId = null, int page = 0, int pageSize = 50) =>
        {
            Result<EmployeeListPage> result = await handler.HandleAsync(
                new GetEmployeesQuery(searchText, departmentId, jobTitleId, status, hasSystemAccess, roleId, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.View);

        employees.MapGet("/me", async (IQueryHandler<GetMyProfileQuery, MyProfile> handler, CancellationToken ct) =>
        {
            Result<MyProfile> result = await handler.HandleAsync(new GetMyProfileQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAuthorization();

        employees.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetEmployeeQuery, EmployeeDetail> handler, CancellationToken ct) =>
        {
            Result<EmployeeDetail> result = await handler.HandleAsync(new GetEmployeeQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.View);

        employees.MapPost("/", async (
            CreateEmployeeCommand command, ICommandHandler<CreateEmployeeCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/employees/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.Create);

        employees.MapPut("/{id:guid}", async (
            Guid id, UpdateEmployeeRequest request, ICommandHandler<UpdateEmployeeCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateEmployeeCommand(
                id, request.FirstNameAr, request.LastNameAr, request.FirstNameEn, request.LastNameEn,
                request.JobTitleId, request.DepartmentId, request.ContractTypeId, request.HireDate,
                request.Notes, request.Email, request.PhoneNumber, request.DateOfBirth, request.Address), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.Update);

        // FR-EMP-005: requires BOTH gates - stacking .RequirePermission twice combines with AND
        // semantics (BuildingBlocks.Web.Authorization.HasPermissionAttribute's own doc comment).
        employees.MapPut("/{id:guid}/identity", async (
            Guid id, UpdateEmployeeIdentityRequest request, ICommandHandler<UpdateEmployeeIdentityCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new UpdateEmployeeIdentityCommand(id, request.EmployeeNumber, request.NationalId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.Update).RequirePermission(HrPermissions.Employees.UpdateIdentity);
    }

    private sealed record UpdateEmployeeRequest(
        string FirstNameAr, string LastNameAr, string? FirstNameEn, string? LastNameEn,
        int JobTitleId, Guid DepartmentId, int ContractTypeId, DateOnly HireDate,
        string? Notes, string? Email, string? PhoneNumber, DateOnly? DateOfBirth, string? Address);

    private sealed record UpdateEmployeeIdentityRequest(string EmployeeNumber, string NationalId);
}
