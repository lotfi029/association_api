using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Kitchens;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Kitchens;

/// <summary>KS-A1 (S11): who sees which kitchens on the staff dashboard. HR (<c>HR.Employees.View</c>)
/// and <c>Kitchen.Kitchens.ViewAll</c> see every kitchen; anyone else sees their own kitchen scope.
/// Staff assignment itself stays in the Kitchen module; HR only reads.</summary>
internal static class KitchenStaffScope
{
    public static IQueryable<Guid> VisibleKitchenIds(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser) =>
        kitchenContext.HasAllKitchens || currentUser.HasPermission(HrPermissions.Employees.View)
            ? db.Kitchens.Select(k => k.Id)
            : db.Kitchens.Where(k => kitchenContext.StaffedKitchenIds.Contains(k.Id)).Select(k => k.Id);
}

/// <summary><c>Kitchen.Kitchens.View</c> OR <c>HR.Employees.View</c>. KS-A1 (S11): one row per staff
/// assignment in the visible kitchens (optionally one kitchen), names from <see cref="IEmployeeDirectory"/>
/// and the leave-today flag from <see cref="ILeaveDirectory"/> (approved vacations covering today), plus
/// the KPIs: active kitchens, staff (distinct employees), on leave today, active kitchens with no staff,
/// employees assigned to more than one kitchen.</summary>
internal sealed class GetKitchenStaffDashboardHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser,
    IEmployeeDirectory employees, ILeaveDirectory leaves, TimeProvider timeProvider)
    : IQueryHandler<GetKitchenStaffDashboardQuery, KitchenStaffDashboard>
{
    public async Task<Result<KitchenStaffDashboard>> HandleAsync(GetKitchenStaffDashboardQuery query, CancellationToken ct = default)
    {
        IQueryable<Guid> visible = KitchenStaffScope.VisibleKitchenIds(db, kitchenContext, currentUser);
        if (query.KitchenId is { } kitchenId)
        {
            visible = visible.Where(id => id == kitchenId);
        }

        var kitchens = await db.Kitchens.Where(k => visible.Contains(k.Id))
            .Select(k => new { k.Id, k.NameAr, k.IsActive })
            .ToListAsync(ct);
        Guid[] kitchenIds = [.. kitchens.Select(k => k.Id)];

        var staff = await db.KitchenStaff.Where(s => kitchenIds.Contains(s.KitchenId))
            .Select(s => new { s.KitchenId, s.EmployeeId, s.AssignedOn })
            .ToListAsync(ct);

        Guid[] employeeIds = [.. staff.Select(s => s.EmployeeId).Distinct()];
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Dictionary<Guid, EmployeeProfileRef> profiles = employeeIds.Length == 0
            ? []
            : (await employees.GetProfilesAsync(employeeIds, ct)).ToDictionary(e => e.Id);
        Dictionary<Guid, OnLeaveRef> onLeave = employeeIds.Length == 0
            ? []
            : (await leaves.GetOnLeaveAsync(employeeIds, today, ct)).GroupBy(l => l.EmployeeId).ToDictionary(g => g.Key, g => g.First());
        var kitchenById = kitchens.ToDictionary(k => k.Id);

        List<KitchenStaffDashboardRow> rows =
        [
            .. staff
                .Select(s =>
                {
                    EmployeeProfileRef? p = profiles.GetValueOrDefault(s.EmployeeId);
                    OnLeaveRef? leave = onLeave.GetValueOrDefault(s.EmployeeId);
                    return new KitchenStaffDashboardRow(
                        s.EmployeeId, p?.EmployeeNumber ?? string.Empty, p?.FullNameAr ?? string.Empty, p?.JobTitleAr, p?.DepartmentAr,
                        s.KitchenId, kitchenById[s.KitchenId].NameAr, s.AssignedOn, p?.IsActive ?? false, leave is not null, leave?.LeaveTypeNameAr);
                })
                .OrderBy(r => r.KitchenNameAr, StringComparer.Ordinal).ThenBy(r => r.EmployeeNumber, StringComparer.Ordinal),
        ];

        HashSet<Guid> staffedKitchens = [.. staff.Select(s => s.KitchenId)];
        var kpis = new KitchenStaffDashboardKpis(
            kitchens.Count(k => k.IsActive),
            employeeIds.Length,
            onLeave.Count,
            kitchens.Count(k => k.IsActive && !staffedKitchens.Contains(k.Id)),
            staff.GroupBy(s => s.EmployeeId).Count(g => g.Select(s => s.KitchenId).Distinct().Count() > 1));

        return Result.Success(new KitchenStaffDashboard(kpis, rows));
    }
}

internal sealed class GetEmployeeKitchensValidator : AbstractValidator<GetEmployeeKitchensQuery>
{
    public GetEmployeeKitchensValidator() => RuleFor(q => q.EmployeeId).NotEmpty();
}

/// <summary><c>Kitchen.Kitchens.View</c> OR <c>HR.Employees.View</c>. KS-A1 (S11): the kitchens one
/// employee works in (within the caller's visible kitchens), for the HR employee drawer.
/// <para>AMS0002 (b) fires because the query names an <c>EmployeeId</c>. The scope here is
/// <see cref="KitchenStaffScope"/> (HR sees every kitchen, others their own kitchens), not the Hr
/// department scope or <c>ApplyKitchenScope</c> - the result is only ever kitchen assignments inside the
/// caller's visible kitchens, never the employee's HR record. Kitchen handler-class pragma 4/8.</para></summary>
#pragma warning disable AMS0002 // scoped by KitchenStaffScope - see the doc comment above. Kitchen handler-class pragma 4/8.
internal sealed class GetEmployeeKitchensHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser)
    : IQueryHandler<GetEmployeeKitchensQuery, IReadOnlyList<EmployeeKitchenItem>>
{
    public async Task<Result<IReadOnlyList<EmployeeKitchenItem>>> HandleAsync(GetEmployeeKitchensQuery query, CancellationToken ct = default)
    {
        IQueryable<Guid> visible = KitchenStaffScope.VisibleKitchenIds(db, kitchenContext, currentUser);

        List<EmployeeKitchenItem> items = await db.KitchenStaff
            .Where(s => s.EmployeeId == query.EmployeeId && visible.Contains(s.KitchenId))
            .Join(db.Kitchens, s => s.KitchenId, k => k.Id, (s, k) => new { k.Id, k.NameAr, k.IsActive, s.AssignedOn })
            .OrderBy(x => x.NameAr).ThenBy(x => x.Id)
            .Select(x => new EmployeeKitchenItem(x.Id, x.NameAr, x.IsActive, x.AssignedOn))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<EmployeeKitchenItem>>(items);
    }
}
#pragma warning restore AMS0002
