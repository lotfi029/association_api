using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

internal sealed class GetLeavesValidator : AbstractValidator<GetLeavesQuery>
{
    public GetLeavesValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(0);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 200);
        RuleFor(q => q.Status).Must(s => s is null || Enum.TryParse<LeaveStatus>(s, out _))
            .WithMessage("Status must be a valid leave status.");
    }
}

/// <summary>HR.Leaves.View, scoped via <c>ApplyScope</c> - the check that catches a missing call
/// (H8's own verification note, same as every other Employee/Leave-rooted query in this module): a
/// manager must see only their managed departments' leaves, minus their own (matches
/// <c>ScopeExtensions.ApplyScope</c>'s <see cref="Domain.Leave"/> overload exactly). See
/// <c>GetLeavesQuery</c>'s own doc comment for why this is one unified list rather than a literal
/// port of the source's separate Pending-only inbox / non-Pending history split.</summary>
internal sealed class GetLeavesHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : IQueryHandler<GetLeavesQuery, LeaveListPage>
{
    public async Task<Result<LeaveListPage>> HandleAsync(GetLeavesQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Leave> scoped = db.Leaves.ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.View);

        if (query.EmployeeId is { } employeeId)
        {
            scoped = scoped.Where(l => l.EmployeeId == employeeId);
        }

        if (query.LeaveTypeId is { } leaveTypeId)
        {
            scoped = scoped.Where(l => l.LeaveTypeId == leaveTypeId);
        }

        if (query.Status is not null && Enum.TryParse(query.Status, out LeaveStatus status))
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

        List<LeaveSummary> items = await scoped
            .OrderByDescending(l => l.RequestedAt)
            .Skip(query.Page * query.PageSize)
            .Take(query.PageSize)
            .Select(l => new LeaveSummary(
                l.Id, l.EmployeeId, l.Employee.FirstNameAr + " " + l.Employee.LastNameAr, l.LeaveTypeId,
                l.LeaveType.NameAr, l.StartDate, l.EndDate, l.HalfDay.ToString(), l.TotalDays,
                l.Status.ToString(), l.RequestedAt, l.DecisionReason))
            .ToListAsync(ct);

        return Result.Success(new LeaveListPage(items, totalCount));
    }
}

internal sealed class GetLeaveValidator : AbstractValidator<GetLeaveQuery>
{
    public GetLeaveValidator() => RuleFor(q => q.Id).NotEmpty();
}

/// <summary>HR.Leaves.View, scoped via <c>ApplyScope</c> chained directly into the fetch - matches
/// H11's <c>GetEmployeeHandler</c> own shape: an out-of-scope id resolves to
/// <see cref="LeaveErrors.NotFound"/> for free, no separate guard call needed for a read.</summary>
internal sealed class GetLeaveHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : IQueryHandler<GetLeaveQuery, LeaveDetail>
{
    public async Task<Result<LeaveDetail>> HandleAsync(GetLeaveQuery query, CancellationToken ct = default)
    {
        LeaveDetail? leave = await db.Leaves
            .ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.View)
            .Where(l => l.Id == query.Id)
            .Select(l => new LeaveDetail(
                l.Id, l.EmployeeId, l.Employee.FirstNameAr + " " + l.Employee.LastNameAr, l.LeaveTypeId,
                l.LeaveType.NameAr, l.StartDate, l.EndDate, l.HalfDay.ToString(), l.TotalDays, l.Reason,
                l.Status.ToString(), l.RequestedBy, l.RequestedAt, l.DecidedBy, l.DecidedAt, l.DecisionReason,
                l.BalanceOverridden))
            .FirstOrDefaultAsync(ct);

        return leave is null
            ? Result.Failure<LeaveDetail>(LeaveErrors.NotFound)
            : Result.Success(leave);
    }
}
