using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts.Leaves;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

/// <summary>HR.Leaves.ViewOwn. No <c>ApplyScope</c> call - matches the deleted domain's own
/// <c>GetMyLeavesHandler</c>: a query filtered to the caller's own id is not something a
/// manager-scope narrowing could ever legitimately apply to - self-service is a scope of exactly
/// one, already as narrow as <c>ApplyScope</c>'s own self-only branch would produce (the same
/// carve-out <c>GetMyProfileHandler</c> established at H11).</summary>
#pragma warning disable AMS0002
internal sealed class GetMyLeavesHandler(HrDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetMyLeaveRequestsQuery, IReadOnlyList<LeaveRequestSummary>>
{
    public async Task<Result<IReadOnlyList<LeaveRequestSummary>>> HandleAsync(GetMyLeaveRequestsQuery query, CancellationToken ct = default)
    {
        var employeeId = Guid.Parse(currentUser.UserId!);

        List<LeaveRequestSummary> items = await db.LeaveRequests
            .Where(l => l.EmployeeId == employeeId)
            .OrderByDescending(l => l.RequestedAt)
            .Select(l => new LeaveRequestSummary(
                l.Id, l.EmployeeId, l.Employee.FirstNameAr + " " + l.Employee.LastNameAr, l.Kind.ToString(),
                l.StartDate, l.EndDate, l.StartTime, l.EndTime, l.Days, l.Hours, l.Reason, l.Status.ToString(),
                l.RequestedBy, l.RequestedAt, l.DecisionReason))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<LeaveRequestSummary>>(items);
    }
}
#pragma warning restore AMS0002
