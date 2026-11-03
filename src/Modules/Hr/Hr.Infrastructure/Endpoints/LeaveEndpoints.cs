using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

/// <summary>
/// LEAVE-2 - the rebuilt leave domain's 10 routes (the 11th, the entitlement override, lives in
/// <c>EmployeeAccessEndpoints</c> under <c>/api/employees/{id}</c> since it names an employee, not
/// a leave request). Replaces the deleted H15/H16/H17 endpoints entirely - vacations, unpaid
/// leave and hourly permissions instead of leave types/balances/per-day rows. Every route matches
/// the owner's own C7 table exactly; nothing added beyond it (no single-request GetById - see
/// <see cref="GetLeaveRequestsQuery"/>'s own doc comment).
/// </summary>
internal sealed class LeaveEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder leaves = app.MapGroup("/api/leaves").WithTags("Leaves");

        leaves.MapPost("/requests", async (
            RequestLeaveCommand command, ICommandHandler<RequestLeaveCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/leaves/requests/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.Request);

        leaves.MapPost("/requests/for-employee", async (
            CreateLeaveForEmployeeCommand command, ICommandHandler<CreateLeaveForEmployeeCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/leaves/requests/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.Create);

        leaves.MapGet("/requests", async (
            IQueryHandler<GetLeaveRequestsQuery, LeaveRequestListPage> handler, CancellationToken ct,
            Guid? employeeId = null, string? kind = null, string? status = null,
            DateOnly? from = null, DateOnly? to = null, int page = 0, int pageSize = 20) =>
        {
            Result<LeaveRequestListPage> result = await handler.HandleAsync(
                new GetLeaveRequestsQuery(employeeId, kind, status, from, to, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.View);

        leaves.MapGet("/requests/mine", async (
            IQueryHandler<GetMyLeaveRequestsQuery, IReadOnlyList<LeaveRequestSummary>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<LeaveRequestSummary>> result = await handler.HandleAsync(new GetMyLeaveRequestsQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.ViewOwn);

        leaves.MapPost("/requests/{id:guid}/approve", async (
            Guid id, ICommandHandler<ApproveLeaveRequestCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ApproveLeaveRequestCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.Approve);

        leaves.MapPost("/requests/{id:guid}/reject", async (
            Guid id, RejectRequest request, ICommandHandler<RejectLeaveRequestCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RejectLeaveRequestCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.Reject);

        leaves.MapPost("/requests/{id:guid}/cancel", async (
            Guid id, CancelRequest request, ICommandHandler<CancelLeaveRequestCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelLeaveRequestCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.Cancel);

        leaves.MapGet("/summary", async (
            IQueryHandler<GetLeaveSummaryQuery, IReadOnlyList<LeaveSummaryRow>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<LeaveSummaryRow>> result = await handler.HandleAsync(new GetLeaveSummaryQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.View);

        leaves.MapGet("/summary/{employeeId:guid}", async (
            Guid employeeId, IQueryHandler<GetEmployeeLeaveSummaryQuery, EmployeeLeaveSummaryDetail> handler, CancellationToken ct) =>
        {
            Result<EmployeeLeaveSummaryDetail> result = await handler.HandleAsync(new GetEmployeeLeaveSummaryQuery(employeeId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.View);

        RouteGroupBuilder policy = app.MapGroup("/api/leaves/policy").WithTags("Leaves");

        policy.MapGet("/", async (IQueryHandler<GetLeavePolicyQuery, LeavePolicySettings> handler, CancellationToken ct) =>
        {
            Result<LeavePolicySettings> result = await handler.HandleAsync(new GetLeavePolicyQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(SettingsPermissions.View);

        policy.MapPut("/", async (
            LeavePolicySettings settings, ICommandHandler<UpdateLeavePolicyCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateLeavePolicyCommand(settings), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(SettingsPermissions.Update);
    }

    private sealed record RejectRequest(string Reason);

    private sealed record CancelRequest(string? Reason);
}
