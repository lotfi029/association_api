using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.LeaveTypes;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.LeaveTypes;

/// <summary>HR.LeaveTypes.View. No validator - a parameterless query. Returns every leave type,
/// active and inactive - matching the source's own <c>GetLeaveTypesQuery(bool IncludeInactive)</c>
/// shape trimmed the same way H9's JobTitle/ContractType lists already were (no filter parameter,
/// the admin screen this feeds needs to see and re-activate inactive rows too).</summary>
internal sealed class GetLeaveTypesHandler(HrDbContext db) : IQueryHandler<GetLeaveTypesQuery, IReadOnlyList<LeaveTypeSummary>>
{
    public async Task<Result<IReadOnlyList<LeaveTypeSummary>>> HandleAsync(GetLeaveTypesQuery query, CancellationToken ct = default)
    {
        List<LeaveTypeSummary> leaveTypes = await db.LeaveTypes
            .OrderBy(l => l.NameAr)
            .Select(l => new LeaveTypeSummary(
                l.Id, l.NameAr, l.NameEn, l.IsPaid, l.RequiresApproval, l.AllowsHalfDay, l.AnnualBalanceDays, l.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<LeaveTypeSummary>>(leaveTypes);
    }
}

internal sealed class GetLeaveTypeValidator : AbstractValidator<GetLeaveTypeQuery>
{
    public GetLeaveTypeValidator() => RuleFor(q => q.Id).GreaterThan(0);
}

/// <summary>HR.LeaveTypes.View. Not in the plan's own WBF-sourced shape (WBF has no GetById for
/// LeaveTypes at all) - added to match this project's own H9 precedent (JobTitle/ContractType both
/// got one beyond WBF's own shape there too), gated on the dedicated <c>HR.LeaveTypes.View</c>
/// permission rather than H9's borrowed <c>Settings.View</c> - LeaveTypes has its own permission
/// group, unlike JobTitle/ContractType (H1's ruling on that FR §4.1 gap).</summary>
internal sealed class GetLeaveTypeHandler(HrDbContext db) : IQueryHandler<GetLeaveTypeQuery, LeaveTypeSummary>
{
    public async Task<Result<LeaveTypeSummary>> HandleAsync(GetLeaveTypeQuery query, CancellationToken ct = default)
    {
        LeaveTypeSummary? leaveType = await db.LeaveTypes
            .Where(l => l.Id == query.Id)
            .Select(l => new LeaveTypeSummary(
                l.Id, l.NameAr, l.NameEn, l.IsPaid, l.RequiresApproval, l.AllowsHalfDay, l.AnnualBalanceDays, l.IsActive))
            .FirstOrDefaultAsync(ct);

        return leaveType is null
            ? Result.Failure<LeaveTypeSummary>(LookupErrors.LeaveTypeNotFound)
            : Result.Success(leaveType);
    }
}
