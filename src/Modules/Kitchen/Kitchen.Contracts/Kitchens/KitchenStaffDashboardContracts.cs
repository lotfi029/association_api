using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Kitchens;

/// <summary>KS-A1 (S11): one kitchen-staff assignment, with names resolved server-side (no GUID-only rows).
/// HR-SLIM: the job title and the on-leave flag are gone with HR's job titles and leaves.</summary>
public sealed record KitchenStaffDashboardRow(
    Guid EmployeeId, string EmployeeNumber, string FullNameAr, string? DepartmentAr,
    Guid KitchenId, string KitchenNameAr, DateOnly AssignedFrom, bool IsActive);

public sealed record KitchenStaffDashboardKpis(
    int ActiveKitchens, int TotalStaff, int KitchensWithNoStaff, int EmployeesInMoreThanOneKitchen);

public sealed record KitchenStaffDashboard(KitchenStaffDashboardKpis Kpis, IReadOnlyList<KitchenStaffDashboardRow> Rows);

/// <summary>KS-A1 (S11): shown in HR (<c>HR.Employees.View</c>) and in Kitchen (<c>Kitchen.Kitchens.View</c>).</summary>
public sealed record GetKitchenStaffDashboardQuery(Guid? KitchenId) : IQuery<KitchenStaffDashboard>;

/// <summary>KS-A1 (S11): the kitchens one employee works in - for the HR employee drawer.</summary>
public sealed record EmployeeKitchenItem(Guid KitchenId, string KitchenNameAr, bool IsActive, DateOnly AssignedFrom);

public sealed record GetEmployeeKitchensQuery(Guid EmployeeId) : IQuery<IReadOnlyList<EmployeeKitchenItem>>;
