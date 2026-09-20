using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Contracts.Leaves;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

/// <summary>
/// H12 - ChangeStatus, Grant (both variants), Revoke, ResetPassword, Unlock, confirmed against
/// Association's real `EmployeeAccessCommands.cs`/`EmployeeAccessService.cs` via a dedicated
/// research pass. AssignRoles/AssignPermissions are NOT here - already fully covered by H4's
/// `/api/employees/{employeeId}/roles` and H5's `/api/employees/{employeeId}/permissions/*`.
/// LEAVE-2/C7 added the leave-entitlement override here rather than under <c>/api/leaves</c> -
/// it names an employee, matching every other route in this file.
/// </summary>
internal sealed class EmployeeAccessEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder employees = app.MapGroup("/api/employees").WithTags("Employees");

        employees.MapPut("/{id:guid}/status", async (
            Guid id, ChangeStatusRequest request, ICommandHandler<ChangeEmployeeStatusCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ChangeEmployeeStatusCommand(id, request.NewStatus, request.TerminationDate), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.ChangeStatus);

        employees.MapPost("/{id:guid}/access/grant", async (
            Guid id, GrantAccessRequest request, ICommandHandler<GrantEmployeeAccessCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new GrantEmployeeAccessCommand(id, request.InitialPassword), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.GrantAccess);

        employees.MapPost("/{id:guid}/access/grant-with-generated-password", async (
            Guid id, ICommandHandler<GrantEmployeeAccessWithGeneratedPasswordCommand, string> handler, CancellationToken ct) =>
        {
            Result<string> result = await handler.HandleAsync(new GrantEmployeeAccessWithGeneratedPasswordCommand(id), ct);
            return result.Match(password => Results.Ok(new { password }), r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.GrantAccess);

        employees.MapPost("/{id:guid}/access/revoke", async (
            Guid id, ICommandHandler<RevokeEmployeeAccessCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RevokeEmployeeAccessCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.RevokeAccess);

        employees.MapPost("/{id:guid}/password-reset", async (
            Guid id, ResetPasswordRequest request, ICommandHandler<ResetEmployeePasswordCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ResetEmployeePasswordCommand(id, request.NewPassword), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.ResetPassword);

        employees.MapPost("/{id:guid}/unlock", async (
            Guid id, ICommandHandler<UnlockEmployeeCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UnlockEmployeeCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.Unlock);

        employees.MapPut("/{id:guid}/leave-entitlement", async (
            Guid id, SetLeaveEntitlementRequest request, ICommandHandler<SetLeaveEntitlementCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new SetLeaveEntitlementCommand(id, request.Year, request.Days, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.SetEntitlement);
    }

    private sealed record ChangeStatusRequest(string NewStatus, DateOnly? TerminationDate);

    private sealed record GrantAccessRequest(string InitialPassword);

    private sealed record ResetPasswordRequest(string NewPassword);

    private sealed record SetLeaveEntitlementRequest(short Year, decimal Days, string Reason);
}
