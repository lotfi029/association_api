using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.ContributionKinds;
using Inventory.Contracts.Lookups;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>B1 (G2) - name resolution for document actors (received/issued by, ...), which the
/// only pre-existing employee list (<c>GET /api/employees</c>, gated on <c>HR.Employees.View</c>)
/// could not serve to a non-HR caller.</summary>
internal sealed class LookupEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder lookups = app.MapGroup("/api/inventory/lookups").WithTags("Inventory.Lookups");

        lookups.MapGet("/employees", async (
            Guid[] ids, IQueryHandler<GetEmployeeNamesQuery, IReadOnlyList<EmployeeLookupItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<EmployeeLookupItem>> result = await handler.HandleAsync(new GetEmployeeNamesQuery(ids), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Warehouses.View);

        // B1.2-1: role-safe under Receipts.View - the existing GET /api/inventory/contribution-kinds
        // (gated Settings.View) stays untouched for the admin CRUD screen.
        lookups.MapGet("/contribution-kinds", async (
            IQueryHandler<GetContributionKindsQuery, IReadOnlyList<ContributionKindSummary>> handler, CancellationToken ct,
            bool includeInactive = false) =>
        {
            Result<IReadOnlyList<ContributionKindSummary>> result =
                await handler.HandleAsync(new GetContributionKindsQuery(includeInactive), ct);
            return result.Match(
                summaries => Results.Ok(summaries.Select(s => new ContributionKindLookupItem(s.Id, s.NameAr, s.IsActive)).ToList()),
                r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.View, KitchenPermissions.Store.Operate);
    }
}
