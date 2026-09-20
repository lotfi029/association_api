using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

/// <summary>HR.Leaves.View, scoped via <c>ApplyScope</c>. <c>employeeId</c>/<c>kind</c>/<c>status</c>/
/// date-range are filters layered on top of the scope, matching the deleted domain's own
/// <c>GetLeavesHandler</c> shape.</summary>
internal sealed class GetLeavesHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : IQueryHandler<GetLeaveRequestsQuery, LeaveRequestListPage>
{
    public async Task<Result<LeaveRequestListPage>> HandleAsync(GetLeaveRequestsQuery query, CancellationToken ct = default)
    {
        IQueryable<LeaveRequest> scoped = db.LeaveRequests.ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.View);

        if (query.EmployeeId is { } employeeId)
        {
            scoped = scoped.Where(l => l.EmployeeId == employeeId);
        }

        if (query.Kind is not null && Enum.TryParse(query.Kind, out LeaveKind kind))
        {
            scoped = scoped.Where(l => l.Kind == kind);
        }

        if (query.Status is not null && Enum.TryParse(query.Status, out LeaveRequestStatus status))
        {
            scoped = scoped.Where(l => l.Status == status);
        }

        if (query.From is { } from)
        {
            scoped = scoped.Where(l => l.EndDate >= from);
        }

        if (query.To is { } to)
        {
            scoped = scoped.Where(l => l.StartDate <= to);
        }

        int totalCount = await scoped.CountAsync(ct);

        List<LeaveRequestSummary> items = await scoped
            .OrderByDescending(l => l.RequestedAt)
            .Skip(query.Page * query.PageSize)
            .Take(query.PageSize)
            .Select(l => new LeaveRequestSummary(
                l.Id, l.EmployeeId, l.Employee.FirstNameAr + " " + l.Employee.LastNameAr, l.Kind.ToString(),
                l.StartDate, l.EndDate, l.StartTime, l.EndTime, l.Days, l.Hours, l.Reason, l.Status.ToString(),
                l.RequestedBy, l.RequestedAt, l.DecisionReason))
            .ToListAsync(ct);

        return Result.Success(new LeaveRequestListPage(items, totalCount));
    }
}
