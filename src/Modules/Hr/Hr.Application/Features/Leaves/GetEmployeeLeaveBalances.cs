using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

internal sealed class GetEmployeeLeaveBalancesValidator : AbstractValidator<GetEmployeeLeaveBalancesQuery>
{
    public GetEmployeeLeaveBalancesValidator()
    {
        RuleFor(q => q.EmployeeId).NotEmpty();
        RuleFor(q => q.Year).GreaterThan((short)2000);
    }
}

/// <summary>
/// HR.Leaves.View. Scoped via the <see cref="Domain.Identity.Employee"/> <c>ApplyScope</c>
/// overload against <c>HR.Employees.View</c>, not a <c>Leave</c>-shaped scope - matches the
/// source's own real `GetEmployeeBalancesAsync` exactly, confirmed by a dedicated research pass:
/// `LeaveBalance` has no `Employee` navigation property to hang a dedicated `ApplyScope` overload
/// on, and "which employees' balances can I see" is the same question every `Employees.View`-
/// scoped read already answers. An out-of-scope employee resolves to an EMPTY LIST here, not
/// `NotFound` - matches the source's own documented choice exactly (confirmed by research, not the
/// usual by-id masking convention this module otherwise follows).
/// </summary>
internal sealed class GetEmployeeLeaveBalancesHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : IQueryHandler<GetEmployeeLeaveBalancesQuery, IReadOnlyList<LeaveBalanceItem>>
{
    public async Task<Result<IReadOnlyList<LeaveBalanceItem>>> HandleAsync(
        GetEmployeeLeaveBalancesQuery query, CancellationToken ct = default)
    {
        bool inScope = await db.Users
            .ApplyScope(currentUser, employeeContext, HrPermissions.Employees.View)
            .AnyAsync(e => e.Id == query.EmployeeId, ct);
        if (!inScope)
        {
            return Result.Success<IReadOnlyList<LeaveBalanceItem>>([]);
        }

        List<LeaveBalanceItem> items = await db.LeaveBalances
            .Where(b => b.EmployeeId == query.EmployeeId && b.Year == query.Year)
            .Join(db.LeaveTypes, b => b.LeaveTypeId, t => t.Id, (b, t) => new { b, t })
            .OrderBy(x => x.t.NameAr)
            .Select(x => new LeaveBalanceItem(
                x.b.LeaveTypeId, x.t.NameAr, x.b.Year, x.b.EntitledDays, x.b.UsedDays, x.b.EntitledDays - x.b.UsedDays))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<LeaveBalanceItem>>(items);
    }
}
