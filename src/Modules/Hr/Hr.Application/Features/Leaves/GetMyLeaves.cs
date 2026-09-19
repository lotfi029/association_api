using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts.Leaves;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

/// <summary>HR.Leaves.ViewOwn. No <c>ApplyScope</c> call - matches the source's real
/// `GetMyLeavesAsync` exactly (its own comment: "same reasoning GetMyAttendanceHandler already
/// uses"). AMS0002-exempt for the genuine reason H11's <c>GetMyProfileHandler</c> already
/// established: a query filtered to the caller's own id is not something a manager-scope narrowing
/// could ever legitimately apply to - self-service is a scope of exactly one, already as narrow as
/// <c>ApplyScope</c>'s own self-only branch would produce.</summary>
#pragma warning disable AMS0002
internal sealed class GetMyLeavesHandler(HrDbContext db, ICurrentUser currentUser) : IQueryHandler<GetMyLeavesQuery, IReadOnlyList<LeaveSummary>>
{
    public async Task<Result<IReadOnlyList<LeaveSummary>>> HandleAsync(GetMyLeavesQuery query, CancellationToken ct = default)
    {
        var employeeId = Guid.Parse(currentUser.UserId!);

        List<LeaveSummary> items = await db.Leaves
            .Where(l => l.EmployeeId == employeeId)
            .OrderByDescending(l => l.RequestedAt)
            .Select(l => new LeaveSummary(
                l.Id, l.EmployeeId, l.Employee.FirstNameAr + " " + l.Employee.LastNameAr, l.LeaveTypeId,
                l.LeaveType.NameAr, l.StartDate, l.EndDate, l.HalfDay.ToString(), l.TotalDays,
                l.Status.ToString(), l.RequestedAt, l.DecisionReason))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<LeaveSummary>>(items);
    }
}
#pragma warning restore AMS0002
