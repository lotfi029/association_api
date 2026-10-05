using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

/// <summary>FIX-7. This query had no validator at all - unlike every other paginated query in the
/// module - so unvalidated <c>Page</c>/<c>PageSize</c> reached <c>GetLeavesHandler</c>'s own
/// <c>Skip</c>/<c>Take</c> directly. Copies <c>GetEmployeesValidator</c>'s shape (same
/// <c>PageSize</c> ceiling - not a new one). <c>Kind</c>/<c>Status</c>, when supplied, must parse
/// to their enums - matching the rule the leave commands already enforce - closing the silent
/// "invalid status filter is dropped, not rejected" gap <c>GetLeavesHandler</c>'s own
/// <c>Enum.TryParse</c>-and-ignore-on-failure pattern left open.</summary>
internal sealed class GetLeavesValidator : AbstractValidator<GetLeaveRequestsQuery>
{
    public GetLeavesValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(0);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 200);
        RuleFor(q => q.Kind).Must(k => k is null || EnumInput.TryParseDefined<LeaveKind>(k, out _))
            .WithMessage("Kind must be a valid leave kind.");
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined<LeaveRequestStatus>(s, out _))
            .WithMessage("Status must be a valid leave request status.");
    }
}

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

        // The `Enum.TryParse` here can no longer fail on a non-null Kind/Status - GetLeavesValidator
        // (FIX-7) already rejects an unparseable one with 400 before this method ever runs. The
        // TryParse form is kept anyway rather than switched to Enum.Parse: it reads identically for
        // the guaranteed-valid case, and it stops a future edit that removes the validator (or adds
        // a new caller that bypasses it) from turning an invalid filter into an unhandled exception
        // instead of silently-then-loudly wrong - the original defect this validator exists to fix.
        if (query.Kind is not null && EnumInput.TryParseDefined(query.Kind, out LeaveKind kind))
        {
            scoped = scoped.Where(l => l.Kind == kind);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out LeaveRequestStatus status))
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
