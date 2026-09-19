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
/// H15 - `Leaves/` part 1: Request, Create, Get, GetList, GetMyLeaves. Confirmed against
/// Association's real `LeaveCommands.cs`/`LeaveQueries.cs`/`LeaveService.cs`/`LeaveQueryService.cs`
/// before writing anything. Request and Create are genuinely two distinct source operations
/// sharing one creation path, not a plan-invented split; Get/GetList have no literal 1:1 WBF
/// match (see <see cref="Hr.Contracts.Leaves.GetLeavesQuery"/>'s own doc comment) and are this
/// session's own documented design decision.
/// <para>
/// H16 - `Leaves/` part 2: Approve, Reject, Cancel, confirmed line-for-line against
/// `LeaveApprovalService.cs` by a dedicated research pass.
/// </para>
/// <para>
/// H17 - `Leaves/` part 3: GetBalances, OverrideBalance, RecalculateBalance. A dedicated research
/// pass confirmed the latter two have no WBF equivalent at all - genuinely new work, not a port,
/// built after confirming the design with the user rather than guessing (see PROGRESS.md's H17
/// entry). Final session of the 21-session plan.
/// </para>
/// </summary>
internal sealed class LeaveEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder leaves = app.MapGroup("/api/leaves").WithTags("Leaves");

        leaves.MapGet("/", async (
            IQueryHandler<GetLeavesQuery, LeaveListPage> handler, CancellationToken ct,
            Guid? employeeId = null, int? leaveTypeId = null, string? status = null,
            DateOnly? from = null, DateOnly? to = null, int page = 0, int pageSize = 50) =>
        {
            Result<LeaveListPage> result = await handler.HandleAsync(
                new GetLeavesQuery(employeeId, leaveTypeId, status, from, to, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.View);

        leaves.MapGet("/mine", async (IQueryHandler<GetMyLeavesQuery, IReadOnlyList<LeaveSummary>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<LeaveSummary>> result = await handler.HandleAsync(new GetMyLeavesQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.ViewOwn);

        leaves.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetLeaveQuery, LeaveDetail> handler, CancellationToken ct) =>
        {
            Result<LeaveDetail> result = await handler.HandleAsync(new GetLeaveQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.View);

        leaves.MapPost("/request", async (
            RequestLeaveCommand command, ICommandHandler<RequestLeaveCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/leaves/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.Request);

        leaves.MapPost("/", async (
            CreateLeaveForEmployeeCommand command, ICommandHandler<CreateLeaveForEmployeeCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/leaves/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.Create);

        leaves.MapPost("/{id:guid}/approve", async (
            Guid id, ICommandHandler<ApproveLeaveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ApproveLeaveCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.Approve);

        leaves.MapPost("/{id:guid}/reject", async (
            Guid id, RejectLeaveRequest request, ICommandHandler<RejectLeaveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RejectLeaveCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.Reject);

        leaves.MapPost("/{id:guid}/cancel", async (
            Guid id, CancelLeaveRequest request, ICommandHandler<CancelLeaveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelLeaveCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.Cancel);

        leaves.MapGet("/balances/{employeeId:guid}", async (
            Guid employeeId, short year, IQueryHandler<GetEmployeeLeaveBalancesQuery, IReadOnlyList<LeaveBalanceItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<LeaveBalanceItem>> result = await handler.HandleAsync(new GetEmployeeLeaveBalancesQuery(employeeId, year), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.View);

        leaves.MapPost("/balances/{employeeId:guid}/override", async (
            Guid employeeId, OverrideBalanceRequest request, ICommandHandler<OverrideLeaveBalanceCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new OverrideLeaveBalanceCommand(employeeId, request.LeaveTypeId, request.Year, request.NewEntitledDays, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.OverrideBalance);

        leaves.MapPost("/balances/{employeeId:guid}/recalculate", async (
            Guid employeeId, RecalculateBalanceRequest request, ICommandHandler<RecalculateLeaveBalanceCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RecalculateLeaveBalanceCommand(employeeId, request.LeaveTypeId, request.Year), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Leaves.OverrideBalance);
    }

    private sealed record RejectLeaveRequest(string Reason);

    private sealed record CancelLeaveRequest(string? Reason);

    private sealed record OverrideBalanceRequest(int LeaveTypeId, short Year, decimal NewEntitledDays, string Reason);

    private sealed record RecalculateBalanceRequest(int LeaveTypeId, short Year);
}
