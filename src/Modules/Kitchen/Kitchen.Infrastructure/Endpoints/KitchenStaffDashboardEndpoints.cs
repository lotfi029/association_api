using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Kitchens;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KS-A1 (S11): the kitchen staff dashboard - one endpoint shown in HR (<c>HR.Employees.View</c>)
/// and in Kitchen (<c>Kitchen.Kitchens.View</c>), plus the per-employee kitchens read for the HR drawer.</summary>
internal sealed class KitchenStaffDashboardEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/kitchen/staff-dashboard", async (
            IQueryHandler<GetKitchenStaffDashboardQuery, KitchenStaffDashboard> handler, CancellationToken ct, Guid? kitchenId = null) =>
        {
            Result<KitchenStaffDashboard> result = await handler.HandleAsync(new GetKitchenStaffDashboardQuery(kitchenId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Kitchen.Staff").RequireAnyPermission(KitchenPermissions.Kitchens.View, HrPermissions.Employees.View);

        app.MapGet("/api/kitchen/staff/by-employee/{employeeId:guid}", async (
            Guid employeeId, IQueryHandler<GetEmployeeKitchensQuery, IReadOnlyList<EmployeeKitchenItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<EmployeeKitchenItem>> result = await handler.HandleAsync(new GetEmployeeKitchensQuery(employeeId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Kitchen.Staff").RequireAnyPermission(KitchenPermissions.Kitchens.View, HrPermissions.Employees.View);
    }
}
