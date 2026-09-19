using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.LeaveTypes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

/// <summary>
/// H14 - LeaveTypes CRUD. 5 operations: the source's own real 3 (Create, Update, GetList) plus
/// GetById, added beyond WBF's own shape to match this project's own H9 precedent
/// (JobTitle/ContractType both got a GetById beyond WBF's shape there too - see
/// <c>GetLeaveTypeHandler</c>'s own doc comment). Gated on the dedicated
/// <c>HR.LeaveTypes.View/Create/Update</c> constants (already declared since H1) - unlike H9's
/// JobTitle/ContractType, which borrow <c>Settings.*</c> because no dedicated permission exists for
/// those two. No delete/deactivate route - confirmed absent from the source (no soft-delete column
/// beyond the plain <c>IsActive</c> flag <c>Update</c> already carries).
/// </summary>
internal sealed class LeaveTypeEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder leaveTypes = app.MapGroup("/api/leave-types").WithTags("LeaveTypes");

        leaveTypes.MapGet("/", async (
            IQueryHandler<GetLeaveTypesQuery, IReadOnlyList<LeaveTypeSummary>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<LeaveTypeSummary>> result = await handler.HandleAsync(new GetLeaveTypesQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.LeaveTypes.View);

        leaveTypes.MapGet("/{id:int}", async (
            int id, IQueryHandler<GetLeaveTypeQuery, LeaveTypeSummary> handler, CancellationToken ct) =>
        {
            Result<LeaveTypeSummary> result = await handler.HandleAsync(new GetLeaveTypeQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.LeaveTypes.View);

        leaveTypes.MapPost("/", async (
            CreateLeaveTypeCommand command, ICommandHandler<CreateLeaveTypeCommand, int> handler, CancellationToken ct) =>
        {
            Result<int> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/leave-types/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(HrPermissions.LeaveTypes.Create);

        leaveTypes.MapPut("/{id:int}", async (
            int id, UpdateLeaveTypeRequest request, ICommandHandler<UpdateLeaveTypeCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateLeaveTypeCommand(
                id, request.NameAr, request.NameEn, request.IsPaid, request.RequiresApproval,
                request.AllowsHalfDay, request.AnnualBalanceDays, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.LeaveTypes.Update);
    }

    private sealed record UpdateLeaveTypeRequest(
        string NameAr, string? NameEn, bool IsPaid, bool RequiresApproval, bool AllowsHalfDay,
        decimal AnnualBalanceDays, bool IsActive);
}
