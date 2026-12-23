using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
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
    public sealed record NeedIdsRequest(IReadOnlyList<Guid>? NeedIds, IReadOnlyList<NeedWarehouseChoice>? Warehouses = null)
    {
        /// <summary>The confirmation's warehouse per need (the last one wins); null when nothing was changed.</summary>
        public IReadOnlyDictionary<Guid, Guid>? Chosen() => Warehouses is not { Count: > 0 } list
            ? null
            : list.GroupBy(w => w.NeedId).ToDictionary(g => g.Key, g => g.Last().WarehouseId);
    }

    public sealed record UndoNeedRequest(Guid NeedId, string? Reason);

    public sealed record NeedWarehouseChoice(Guid NeedId, Guid WarehouseId);

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        // Each press has a «/preview» twin: the same checks and plan, nothing written (the confirmation before «تنفيذ»).
        foreach (bool preview in new[] { false, true })
        {
            app.MapPost("/api/inventory/stock-issues/from-needs" + (preview ? "/preview" : ""), async (
                NeedIdsRequest request, ICommandHandler<IssueFromNeedsCommand, NeedPressResult> handler, CancellationToken ct) =>
            {
                Result<NeedPressResult> result = await handler.HandleAsync(new IssueFromNeedsCommand(request.NeedIds ?? [], request.Chosen(), preview), ct);
                return result.Match(Results.Ok, r => r.ToProblem());
            }).WithTags("Inventory.Needs").RequirePermission(InventoryPermissions.StockEntries.Create);
        }

        foreach (bool preview in new[] { false, true })
        {
            app.MapPost("/api/inventory/lendings/from-needs" + (preview ? "/preview" : ""), async (
                NeedIdsRequest request, ICommandHandler<LendFromNeedsCommand, NeedPressResult> handler, CancellationToken ct) =>
            {
                Result<NeedPressResult> result = await handler.HandleAsync(new LendFromNeedsCommand(request.NeedIds ?? [], request.Chosen(), preview), ct);
                return result.Match(Results.Ok, r => r.ToProblem());
            }).WithTags("Inventory.Needs").RequirePermission(InventoryPermissions.Lending.Manage);
        }

        foreach (bool preview in new[] { false, true })
        {
            app.MapPost("/api/inventory/purchase-orders/from-needs" + (preview ? "/preview" : ""), async (
                NeedIdsRequest request, ICommandHandler<BuyFromNeedsCommand, NeedPressResult> handler, CancellationToken ct) =>
            {
                Result<NeedPressResult> result = await handler.HandleAsync(new BuyFromNeedsCommand(request.NeedIds ?? [], request.Chosen(), preview), ct);
                return result.Match(Results.Ok, r => r.ToProblem());
            }).WithTags("Inventory.Needs").RequirePermission(InventoryPermissions.PurchaseOrders.Manage);
        }

        // «عكس» from a need: its issues and every need they serve; the preview names them, the call cancels all of them or none.
        foreach (bool preview in new[] { false, true })
        {
            app.MapPost("/api/inventory/stock-issues/undo-need" + (preview ? "/preview" : ""), async (
                UndoNeedRequest request, ICommandHandler<UndoNeedIssuesCommand, NeedUndoResult> handler, CancellationToken ct) =>
            {
                Result<NeedUndoResult> result = await handler.HandleAsync(new UndoNeedIssuesCommand(request.NeedId, request.Reason ?? string.Empty, preview), ct);
                return result.Match(Results.Ok, r => r.ToProblem());
            }).WithTags("Inventory.Needs").RequirePermission(InventoryPermissions.StockEntries.Cancel);
        }

        app.MapGet("/api/inventory/needs/supply", async (
            Guid[]? itemIds, IQueryHandler<GetNeedSupplyQuery, IReadOnlyList<NeedItemSupply>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<NeedItemSupply>> result = await handler.HandleAsync(new GetNeedSupplyQuery(itemIds ?? []), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Inventory.Needs")
          .RequireAnyPermission(BeneficiariesPermissions.Beneficiaries.View, InventoryPermissions.Stock.View);
    }
}
