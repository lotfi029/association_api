using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Hr.Application.Features.Permissions;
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
/// <c>Select</c>, never load-then-map. The roles of the page's people come in one more read; their
/// names go only to a caller who may read a person's roles elsewhere (<see cref="PersonRoleNames"/>).
/// <c>MayManage</c> is <see cref="PrivilegeGuard"/>'s answer for the whole page; the exceptions that end soon are those of
/// <see cref="ExpiringSoon"/>, only for a caller who may read <c>GET /api/permissions/expiring</c> (association_docs#182).
/// </summary>
internal sealed class GetEmployeesHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, IEffectivePermissionService permissions, TimeProvider timeProvider)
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
                EF.Functions.ILike(e.FirstNameAr + " " + e.LastNameAr, search, esc) // the name as the list shows it
                || EF.Functions.ILike(e.EmployeeNumber, search, esc)
                || EF.Functions.ILike(e.NationalId, search, esc));
        }

        if (query.DepartmentId is { } departmentId)
        {
            scoped = scoped.Where(e => e.DepartmentId == departmentId);
        }
        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out EmploymentStatus status))
        {
            scoped = scoped.Where(e => e.EmploymentStatus == status);
        }

        if (query.HasSystemAccess is { } hasSystemAccess)
        {
            scoped = scoped.Where(e => e.HasSystemAccess == hasSystemAccess);
        }

        // association_docs#266: ignored, not refused or emptied, so the answer never says whether anyone holds the role.
        if (query.RoleId is { } roleId && PersonRoleNames.MayRead(currentUser))
        {
            scoped = scoped.Where(e => db.UserRoles.Any(ur => ur.UserId == e.Id && ur.RoleId == roleId));
        }

        int totalCount = await scoped.CountAsync(ct);

        var rows = await scoped
            .OrderBy(e => e.FirstNameAr).ThenBy(e => e.LastNameAr).ThenBy(e => e.Id) // RV6 (HR-L8): a unique tie-breaker for stable pages
            .Skip(query.Page * query.PageSize)
            .Take(query.PageSize)
            .Select(e => new
            {
                e.Id,
                e.EmployeeNumber,
                FullNameAr = e.FirstNameAr + " " + e.LastNameAr,
                DepartmentNameAr = e.Department.NameAr,
                EmploymentStatus = e.EmploymentStatus.ToString(),
                e.HasSystemAccess,
                e.LockoutEnd,
                e.MustChangePassword,
            })
            .ToListAsync(ct);
        Guid[] ids = [.. rows.Select(r => r.Id)];
        DateTimeOffset now = timeProvider.GetUtcNow();

        PersonRoleNames roles = await PersonRoleNames.LoadAsync(db, currentUser, ids, ct);

        int? noticeDays = null;
        Dictionary<Guid, DateTimeOffset?> exceptionEnds = [];
        if (currentUser.HasPermission(HrPermissions.Employees.AssignPermissions))
        {
            int days = await ExpiringSoon.NoticeDaysAsync(db, ct);
            noticeDays = days;
            exceptionEnds = await ExpiringSoon.Of(db, now, days)
                .Where(o => ids.Contains(o.UserId))
                .GroupBy(o => o.UserId)
                .Select(g => new { UserId = g.Key, EndsAt = g.Min(o => o.ExpiresAt) })
                .ToDictionaryAsync(o => o.UserId, o => o.EndsAt, ct);
        }

        IReadOnlySet<Guid> manageable = await PrivilegeGuard.TargetsWithinActorAsync(permissions, currentUser, ids, ct);

        List<EmployeeListItem> items = [.. rows.Select(r => new EmployeeListItem(
            r.Id, r.EmployeeNumber, r.FullNameAr, r.DepartmentNameAr, r.EmploymentStatus, r.HasSystemAccess,
            roles.NamesOf(r.Id),
            r.HasSystemAccess && r.LockoutEnd > now ? r.LockoutEnd : null,
            r.MustChangePassword, exceptionEnds.GetValueOrDefault(r.Id), manageable.Contains(r.Id), roles.HasRole(r.Id)))];

        return Result.Success(new EmployeeListPage(items, totalCount, noticeDays));
    }
}
