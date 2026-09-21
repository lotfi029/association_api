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
/// for a read.</summary>
internal sealed class GetEmployeeHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : IQueryHandler<GetEmployeeQuery, EmployeeDetail>
{
    public async Task<Result<EmployeeDetail>> HandleAsync(GetEmployeeQuery query, CancellationToken ct = default)
    {
        EmployeeDetail? employee = await db.Users
            .ApplyScope(currentUser, employeeContext, HrPermissions.Employees.View)
            .Where(e => e.Id == query.Id)
            .Select(e => new EmployeeDetail(
                e.Id, e.EmployeeNumber, e.FirstNameAr, e.LastNameAr, e.FirstNameEn, e.LastNameEn, e.NationalId,
                e.Email, e.PhoneNumber, e.JobTitleId, e.JobTitle.NameAr, e.DepartmentId, e.Department.NameAr,
                e.ContractTypeId, e.ContractType.NameAr, e.HireDate, e.DateOfBirth, e.TerminationDate,
                e.EmploymentStatus.ToString(), e.HasSystemAccess, e.MustChangePassword, e.Notes, e.LockoutEnd, e.Address,
                e.ProfileImageFileId))
            .FirstOrDefaultAsync(ct);

        return employee is null
            ? Result.Failure<EmployeeDetail>(EmployeeErrors.NotFound)
            : Result.Success(employee);
    }
}
