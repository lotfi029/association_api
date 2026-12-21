using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>NWF N2 (04 "Inventory (documents made from needs)"): the «تنفيذ» / «شراء» presses and the stock card read.
/// The presses sit outside the document group on purpose: they create documents, so they take no <c>If-Match</c>. Each
/// answers 200 with what was made and what was refused per need; a hidden or unreadable need is refused as Need.NotFound.</summary>
internal sealed class NeedEndpoints : IEndpoint
{
    public sealed record NeedIdsRequest(IReadOnlyList<Guid>? NeedIds);

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/inventory/stock-issues/from-needs", async (
            NeedIdsRequest request, ICommandHandler<IssueFromNeedsCommand, NeedPressResult> handler, CancellationToken ct) =>
        {
            Result<NeedPressResult> result = await handler.HandleAsync(new IssueFromNeedsCommand(request.NeedIds ?? []), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Inventory.Needs").RequirePermission(InventoryPermissions.StockEntries.Create);

        app.MapPost("/api/inventory/lendings/from-needs", async (
            NeedIdsRequest request, ICommandHandler<LendFromNeedsCommand, NeedPressResult> handler, CancellationToken ct) =>
        {
            Result<NeedPressResult> result = await handler.HandleAsync(new LendFromNeedsCommand(request.NeedIds ?? []), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Inventory.Needs").RequirePermission(InventoryPermissions.Lending.Manage);

        app.MapPost("/api/inventory/purchase-orders/from-needs", async (
            NeedIdsRequest request, ICommandHandler<BuyFromNeedsCommand, NeedPressResult> handler, CancellationToken ct) =>
        {
            Result<NeedPressResult> result = await handler.HandleAsync(new BuyFromNeedsCommand(request.NeedIds ?? []), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Inventory.Needs").RequirePermission(InventoryPermissions.PurchaseOrders.Manage);

        app.MapGet("/api/inventory/needs/supply", async (
            Guid[]? itemIds, IQueryHandler<GetNeedSupplyQuery, IReadOnlyList<NeedItemSupply>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<NeedItemSupply>> result = await handler.HandleAsync(new GetNeedSupplyQuery(itemIds ?? []), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Inventory.Needs")
          .RequireAnyPermission(BeneficiariesPermissions.Beneficiaries.View, InventoryPermissions.Stock.View);
    }
}
