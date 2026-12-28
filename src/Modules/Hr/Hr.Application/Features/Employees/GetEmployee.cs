using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class GetEmployeeValidator : AbstractValidator<GetEmployeeQuery>
{
    public GetEmployeeValidator() => RuleFor(q => q.Id).NotEmpty();
}

/// <summary>HR.Employees.View. Chains <c>ApplyScope</c> directly into the same query that fetches
/// the row - matches the source's own real `GetByIdAsync` shape (confirmed against source before
/// writing this, not the separate-probe-then-fetch shape <c>ScopeGuard</c> exists for). An
/// out-of-scope id resolves to <see cref="EmployeeErrors.NotFound"/> here for free, from
/// <c>ApplyScope</c> narrowing the row out of the query entirely - no separate guard call needed
/// for a read. <c>MayManage</c> is the answer of the guard the write routes run, so the screen and the refusal
/// can't disagree. <c>RoleNamesAr</c> and <c>HasRole</c> are the employees list's own (<see cref="PersonRoleNames"/>).</summary>
internal sealed class GetEmployeeHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, IEffectivePermissionService permissions)
    : IQueryHandler<GetEmployeeQuery, EmployeeDetail>
{
    public async Task<Result<EmployeeDetail>> HandleAsync(GetEmployeeQuery query, CancellationToken ct = default)
    {
        EmployeeDetail? employee = await db.Users
            .ApplyScope(currentUser, employeeContext, HrPermissions.Employees.View)
            .Where(e => e.Id == query.Id)
            .Select(e => new EmployeeDetail(
                e.Id, e.EmployeeNumber, e.FirstNameAr, e.LastNameAr, e.NationalId,
                e.Email, e.PhoneNumber, e.DepartmentId, e.Department.NameAr,
                e.HireDate, e.DateOfBirth, e.TerminationDate,
                e.EmploymentStatus.ToString(), e.HasSystemAccess, e.MustChangePassword, e.Notes, e.LockoutEnd, e.Address, false,
                e.SecurityStamp != null, // CanHoldRoles: what AssignRoleHandler asks
                null, false))
            .FirstOrDefaultAsync(ct);

        if (employee is null)
        {
            return Result.Failure<EmployeeDetail>(EmployeeErrors.NotFound);
        }

        Result withinActor = await PrivilegeGuard.EnsureTargetWithinActorAsync(permissions, currentUser, employee.Id, ct);
        PersonRoleNames roles = await PersonRoleNames.LoadAsync(db, currentUser, [employee.Id], ct);
        return Result.Success(employee with
        {
            MayManage = withinActor.IsSuccess,
            RoleNamesAr = roles.NamesOf(employee.Id),
            HasRole = roles.HasRole(employee.Id),
        });
    }
}
