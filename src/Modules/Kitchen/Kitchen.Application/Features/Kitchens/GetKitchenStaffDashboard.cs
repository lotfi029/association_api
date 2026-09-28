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

/// <summary>KS-A1 (S11), corrected by FIX-1 (A6): which staff rows the caller sees on the staff dashboard and the
/// by-employee read. Staff assignment itself stays in the Kitchen module; HR only reads.
/// <list type="bullet">
/// <item><b>Org-wide</b>: <c>Kitchen.Kitchens.ViewAll</c> (<see cref="IKitchenContext.HasAllKitchens"/>), or
/// <c>HR.Employees.View</c> held org-wide (<c>!IEmployeeContext.IsScopeLimitedFor(HR.Employees.View)</c>) - HR, Admin.</item>
/// <item><b>Department-scoped HR</b> (the Manager role holds <c>HR.Employees.View</c> only for its own departments): the
/// staff rows of employees in the caller's managed departments (and the caller), plus every row of the caller's own
/// staffed kitchens. KS-A1 treated any holder as org-wide - a Manager saw every kitchen's staff and leave.</item>
/// <item><b>Anyone else</b>: the rows of the caller's own staffed kitchens.</item>
/// </list></summary>
internal sealed class KitchenStaffScope
{
    private KitchenStaffScope(bool orgWide, IReadOnlyCollection<Guid> ownKitchens, IReadOnlyCollection<Guid> employees)
    {
        OrgWide = orgWide;
        OwnKitchens = [.. ownKitchens];
        Employees = [.. employees];
    }

    public bool OrgWide { get; }
    public Guid[] OwnKitchens { get; }
    public Guid[] Employees { get; }

    public static async Task<KitchenStaffScope> ResolveAsync(
        IKitchenContext kitchenContext, ICurrentUser currentUser, IEmployeeContext employeeContext, IEmployeeDirectory directory, CancellationToken ct)
    {
        bool hrView = currentUser.HasPermission(HrPermissions.Employees.View);
        if (kitchenContext.HasAllKitchens || hrView && !employeeContext.IsScopeLimitedFor(HrPermissions.Employees.View))
        {
            return new KitchenStaffScope(true, [], []);
        }

        List<Guid> employees = [];
        if (hrView)
        {
            employees.AddRange(await directory.GetIdsInDepartmentsAsync(employeeContext.ManagedDepartmentIds, ct));
            employees.Add(employeeContext.EmployeeId);
        }

        return new KitchenStaffScope(false, kitchenContext.StaffedKitchenIds, employees);
    }

    public IQueryable<Domain.Kitchens.KitchenStaff> Filter(IQueryable<Domain.Kitchens.KitchenStaff> staff) =>
        OrgWide ? staff : staff.Where(s => OwnKitchens.Contains(s.KitchenId) || Employees.Contains(s.EmployeeId));
}

/// <summary><c>Kitchen.Kitchens.View</c> OR <c>HR.Employees.View</c>. KS-A1 (S11): one row per staff
/// assignment in the visible kitchens (optionally one kitchen), names from <see cref="IEmployeeDirectory"/>
/// and the leave-today flag from <see cref="ILeaveDirectory"/> (approved vacations covering today), plus
/// the KPIs: active kitchens, staff (distinct employees), on leave today, active kitchens with no staff,
/// employees assigned to more than one kitchen.</summary>
internal sealed class GetKitchenStaffDashboardHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IEmployeeContext employeeContext,
    IEmployeeDirectory employees, ILeaveDirectory leaves, TimeProvider timeProvider)
    : IQueryHandler<GetKitchenStaffDashboardQuery, KitchenStaffDashboard>
{
    public async Task<Result<KitchenStaffDashboard>> HandleAsync(GetKitchenStaffDashboardQuery query, CancellationToken ct = default)
    {
        KitchenStaffScope scope = await KitchenStaffScope.ResolveAsync(kitchenContext, currentUser, employeeContext, employees, ct);
        IQueryable<Domain.Kitchens.KitchenStaff> staffRows = scope.Filter(db.KitchenStaff);
        if (query.KitchenId is { } kitchenId)
        {
            staffRows = staffRows.Where(s => s.KitchenId == kitchenId);
        }

        var staff = await staffRows
            .Select(s => new { s.KitchenId, s.EmployeeId, s.AssignedOn })
            .ToListAsync(ct);

        // Kitchens shown: every kitchen when org-wide, else the caller's own kitchens plus those holding a visible row.
        Guid[] rowKitchens = [.. staff.Select(s => s.KitchenId).Distinct()];
        Guid[] ownKitchens = scope.OwnKitchens;
        IQueryable<Domain.Kitchens.KitchenSite> kitchenQuery = scope.OrgWide
            ? db.Kitchens
            : db.Kitchens.Where(k => ownKitchens.Contains(k.Id) || rowKitchens.Contains(k.Id));
        if (query.KitchenId is { } onlyKitchen)
        {
            kitchenQuery = kitchenQuery.Where(k => k.Id == onlyKitchen);
        }

        var kitchens = await kitchenQuery
            .Select(k => new { k.Id, k.NameAr, k.IsActive })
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
/// <see cref="KitchenStaffScope"/> (FIX-1 A6: org-wide only for <c>Kitchens.ViewAll</c> or org-wide
/// <c>HR.Employees.View</c>; a department-scoped Manager sees employees of their departments plus their own kitchens;
/// anyone else their own kitchens) - the same rule as the dashboard, not <c>ApplyScope</c>/<c>ApplyKitchenScope</c>. The
/// result is only ever kitchen assignments the caller may see, never the employee's HR record. Kitchen handler-class
/// pragma 4/8 (unchanged).</para></summary>
#pragma warning disable AMS0002 // scoped by KitchenStaffScope (FIX-1 A6 rule) - see the doc comment above. Kitchen handler-class pragma 4/8.
internal sealed class GetEmployeeKitchensHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IEmployeeContext employeeContext, IEmployeeDirectory employees)
    : IQueryHandler<GetEmployeeKitchensQuery, IReadOnlyList<EmployeeKitchenItem>>
{
    public async Task<Result<IReadOnlyList<EmployeeKitchenItem>>> HandleAsync(GetEmployeeKitchensQuery query, CancellationToken ct = default)
    {
        KitchenStaffScope scope = await KitchenStaffScope.ResolveAsync(kitchenContext, currentUser, employeeContext, employees, ct);

        List<EmployeeKitchenItem> items = await scope.Filter(db.KitchenStaff)
            .Where(s => s.EmployeeId == query.EmployeeId)
            .Join(db.Kitchens, s => s.KitchenId, k => k.Id, (s, k) => new { k.Id, k.NameAr, k.IsActive, s.AssignedOn })
            .OrderBy(x => x.NameAr).ThenBy(x => x.Id)
            .Select(x => new EmployeeKitchenItem(x.Id, x.NameAr, x.IsActive, x.AssignedOn))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<EmployeeKitchenItem>>(items);
    }
}
#pragma warning restore AMS0002
