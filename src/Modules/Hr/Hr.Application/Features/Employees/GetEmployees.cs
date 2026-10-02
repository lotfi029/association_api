using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Enums;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class GetEmployeesValidator : AbstractValidator<GetEmployeesQuery>
{
    public GetEmployeesValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(0);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 200);
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined<EmploymentStatus>(s, out _))
            .WithMessage("Status must be a valid employment status.");
    }
}

/// <summary>
/// HR.Employees.View. FR-EMP-009's filters. Scoped via <c>ApplyScope</c> - this is the check that
/// catches a missing call (H8's own verification note): a manager must see only their managed
/// departments' employees, minus themselves. Projects straight to the list DTO via
/// <c>Select</c>, never load-then-map.
/// </summary>
internal sealed class GetEmployeesHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : IQueryHandler<GetEmployeesQuery, EmployeeListPage>
{
    public async Task<Result<EmployeeListPage>> HandleAsync(GetEmployeesQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Identity.Employee> scoped = db.Users.ApplyScope(currentUser, employeeContext, HrPermissions.Employees.View);

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            // RV6 (HR-L8): escaped (B1's LikePattern) - % and _ in a search were wildcards.
            string search = LikePattern.Contains(query.SearchText)!;
            const string esc = LikePattern.EscapeChar;
            scoped = scoped.Where(e =>
                EF.Functions.ILike(e.FirstNameAr, search, esc) || EF.Functions.ILike(e.LastNameAr, search, esc)
                || e.FirstNameEn != null && EF.Functions.ILike(e.FirstNameEn, search, esc)
                || e.LastNameEn != null && EF.Functions.ILike(e.LastNameEn, search, esc)
                || EF.Functions.ILike(e.EmployeeNumber, search, esc)
                || EF.Functions.ILike(e.NationalId, search, esc));
        }

        if (query.DepartmentId is { } departmentId)
        {
            scoped = scoped.Where(e => e.DepartmentId == departmentId);
        }

        if (query.JobTitleId is { } jobTitleId)
        {
            scoped = scoped.Where(e => e.JobTitleId == jobTitleId);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out EmploymentStatus status))
        {
            scoped = scoped.Where(e => e.EmploymentStatus == status);
        }

        if (query.HasSystemAccess is { } hasSystemAccess)
        {
            scoped = scoped.Where(e => e.HasSystemAccess == hasSystemAccess);
        }

        if (query.RoleId is { } roleId)
        {
            scoped = scoped.Where(e => db.UserRoles.Any(ur => ur.UserId == e.Id && ur.RoleId == roleId));
        }

        int totalCount = await scoped.CountAsync(ct);

        List<EmployeeListItem> items = await scoped
            .OrderBy(e => e.FirstNameAr).ThenBy(e => e.LastNameAr).ThenBy(e => e.Id) // RV6 (HR-L8): a unique tie-breaker for stable pages
            .Skip(query.Page * query.PageSize)
            .Take(query.PageSize)
            .Select(e => new EmployeeListItem(
                e.Id, e.EmployeeNumber, e.FirstNameAr + " " + e.LastNameAr,
                e.FirstNameEn != null && e.LastNameEn != null ? e.FirstNameEn + " " + e.LastNameEn : null,
                e.Department.NameAr, e.JobTitle.NameAr, e.EmploymentStatus.ToString(), e.HasSystemAccess))
            .ToListAsync(ct);

        return Result.Success(new EmployeeListPage(items, totalCount));
    }
}
