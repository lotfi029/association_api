using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts.Funds;
using Kitchen.Contracts;
using Kitchen.Contracts.Lookups;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>
/// B1 (G1/G2) - reference lookups a Cook (whose 23 permissions are all <c>Kitchen.*</c>) needs to
/// make sense of recipe ingredients, requests, stock and the beneficiary picker: product, warehouse
/// and beneficiary names, plus employee-actor name resolution.
/// <para>
/// The route group is <c>/api/kitchen/lookups</c> - SINGULAR "kitchen" - deliberately distinct from
/// <c>KitchenEndpoints.cs</c>'s own PLURAL <c>/api/kitchens</c> group. Not a typo: these are
/// cross-module reference reads (Inventory/Beneficiaries data, re-exposed through Kitchen's own
/// DTOs), not Kitchen's own aggregate endpoints, and the plan that specified this session drew the
/// naming split deliberately to keep the two visually distinct in route tables and client code.
/// </para>
/// </summary>
internal sealed class LookupEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder lookups = app.MapGroup("/api/kitchen/lookups").WithTags("Kitchen.Lookups");

        lookups.MapGet("/employees", async (
            Guid[] ids, IQueryHandler<GetKitchenEmployeeNamesQuery, IReadOnlyList<EmployeeLookupItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<EmployeeLookupItem>> result = await handler.HandleAsync(new GetKitchenEmployeeNamesQuery(ids), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(KitchenPermissions.Production.View, KitchenPermissions.Meals.View, KitchenPermissions.Stock.View, KitchenPermissions.Settings.View);

        lookups.MapGet("/products", async (
            IQueryHandler<GetProductLookupQuery, IReadOnlyList<ProductLookupItem>> handler, CancellationToken ct,
            string? search = null, Guid[]? ids = null, int take = 20) =>
        {
            Result<IReadOnlyList<ProductLookupItem>> result = await handler.HandleAsync(new GetProductLookupQuery(search, ids, take), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(KitchenPermissions.Production.View, KitchenPermissions.Meals.View, KitchenPermissions.Stock.View, KitchenPermissions.Settings.View);

        lookups.MapGet("/warehouses", async (
            IQueryHandler<GetWarehouseLookupQuery, IReadOnlyList<WarehouseLookupItem>> handler, CancellationToken ct, string? kind = null) =>
        {
            Result<IReadOnlyList<WarehouseLookupItem>> result = await handler.HandleAsync(new GetWarehouseLookupQuery(kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(KitchenPermissions.Production.View, KitchenPermissions.Meals.View, KitchenPermissions.Stock.View, KitchenPermissions.Settings.View);

        // No page asks for a fund any more: Finance picks the one that serves the kitchen. Kept for browser tabs opened before
        // that change, whose windows won't save without a choice (it is ignored). Remove it with the next clean-up.
        lookups.MapGet("/funds", async (IFundDirectory funds, CancellationToken ct) =>
        {
            IReadOnlyList<FundRef> rows = await funds.ListAsync(activeOnly: true, ct);
            return Results.Ok(rows.Select(f => new FundLookupItem(f.Id, f.Code, f.NameAr, f.IsActive)).ToList());
        }).RequireAnyPermission(KitchenPermissions.Production.View, KitchenPermissions.Meals.View, KitchenPermissions.Stock.View, KitchenPermissions.Settings.View);

        lookups.MapGet("/beneficiaries", async (
            IQueryHandler<GetBeneficiaryLookupQuery, IReadOnlyList<BeneficiaryLookupItem>> handler, CancellationToken ct,
            string? search = null, Guid[]? ids = null, int take = 20) =>
        {
            Result<IReadOnlyList<BeneficiaryLookupItem>> result = await handler.HandleAsync(new GetBeneficiaryLookupQuery(search, ids, take), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MealDistributions.View);
    }
}
