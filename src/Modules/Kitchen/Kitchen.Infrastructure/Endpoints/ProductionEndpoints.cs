using System.Text.Json;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KV2-K6 (plan §C.6 "Requests and lines", "Materials"): production requests and lines, the supply plan, material
/// requests, transfer receipt, the kitchen store view and the extras on lines.
/// Gates: <c>Kitchen.Production.View</c> reads requests/lines/supply plans; <c>.Create</c> writes and approves them; <c>.Cancel</c>
/// cancels a line; <c>Kitchen.MaterialRequests.*</c> asks for and cancels materials; <c>Kitchen.Deliveries.*</c> lists and
/// receives transfers; <c>Kitchen.Stock.View</c> reads the store; <c>Kitchen.Extras.*</c> the extras.</summary>
internal sealed class ProductionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder k = app.MapGroup("/api/kitchen").WithTags("Kitchen.Production");

        // D3: production lines - the production document.
        k.MapGet("/production-lines", async (IQueryHandler<GetProductionLinesQuery, IReadOnlyList<ProductionLineSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? fundId = null, Guid? warehouseId = null, Guid? mealId = null, string? status = null, DateOnly? from = null,
            DateOnly? to = null, int? page = null, int? pageSize = null, string? search = null, bool? createdByMe = null) =>
            (await handler.HandleAsync(new GetProductionLinesQuery(fundId, warehouseId, mealId, status, from, to, page, pageSize, search, createdByMe), ct))
                .Match(l => ListResults.Ok(l, http), e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapPost("/production-lines", async (CreateProductionLineCommand command, ICommandHandler<CreateProductionLineCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/kitchen/production-lines/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapGet("/production-lines/names", async (Guid[] ids, IQueryHandler<GetProductionLineNamesQuery, IReadOnlyList<ProductionLineName>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProductionLineNamesQuery(ids), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapGet("/production-lines/leftovers", async (IQueryHandler<GetLineLeftoversQuery, IReadOnlyList<LineLeftover>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLineLeftoversQuery(), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapGet("/production-lines/facets", async (IQueryHandler<GetProductionLineFacetsQuery, ProductionLineFacets> handler, CancellationToken ct,
            Guid? fundId = null, Guid? warehouseId = null, Guid? mealId = null, string? status = null, DateOnly? from = null,
            DateOnly? to = null, string? search = null, bool? createdByMe = null) =>
            (await handler.HandleAsync(new GetProductionLineFacetsQuery(new GetProductionLinesQuery(fundId, warehouseId, mealId, status, from, to, null, null, search, createdByMe)), ct))
                .Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapGet("/board", async (IQueryHandler<GetKitchenBoardQuery, KitchenBoard> handler, CancellationToken ct, DateOnly? date = null, string? search = null) =>
            (await handler.HandleAsync(new GetKitchenBoardQuery(date, search), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapGet("/production-lines/preview", async (Guid mealId, int servings, IQueryHandler<GetProductionLinePreviewQuery, ProductionLinePreview> handler,
            CancellationToken ct, Guid? recipeVersionId = null, Guid? warehouseId = null) =>
                (await handler.HandleAsync(new GetProductionLinePreviewQuery(mealId, recipeVersionId, servings, warehouseId), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapGet("/production-lines/{id:guid}", async (Guid id, IQueryHandler<GetProductionLineQuery, ProductionLineDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProductionLineQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapPut("/production-lines/{id:guid}", async (Guid id, UpdateProductionLineRequest r, ICommandHandler<UpdateProductionLineCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateProductionLineCommand(id, r.Servings, r.PlannedDate, r.RecipeVersionId, r.FundId, r.WarehouseId, r.SetSources, r.Notes, r.SetNotes), ct))
                .Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapPut("/production-lines/{id:guid}/name", async (Guid id, RenameProductionLineRequest r, ICommandHandler<RenameProductionLineCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RenameProductionLineCommand(id, r.NameAr), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapPut("/production-lines/{id:guid}/sponsor", async (Guid id, SetLineSponsorRequest r, ICommandHandler<SetLineSponsorCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetLineSponsorCommand(id, r.SponsorSupplierId), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        // D5/D6, NOAPP: activate one Draft line («تفعيل») - its ingredients are fixed and it draws on its warehouse; the rest is to buy.
        ApprovalGone.Map(k, "/production-lines/{id:guid}/approve", "POST /api/kitchen/production-lines/{id}/activate");
        k.MapPost("/production-lines/{id:guid}/activate", async (Guid id, ICommandHandler<ApproveProductionLineCommand, LineSupplyPlan> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ApproveProductionLineCommand(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapPost("/production-lines/{id:guid}/cancel", async (Guid id, LineReasonRequest r, ICommandHandler<CancelProductionLineCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelProductionLineCommand(id, r.Reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Cancel);
        k.MapGet("/production-lines/{id:guid}/supply-plan", async (Guid id, IQueryHandler<GetSupplyPlanQuery, LineSupplyPlan> handler, CancellationToken ct,
            Guid? sourceWarehouseId = null) =>
            (await handler.HandleAsync(new GetSupplyPlanQuery(id, sourceWarehouseId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapGet("/production-lines/{id:guid}/materials", async (Guid id, IQueryHandler<GetLineMaterialsQuery, LineMaterialsView> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLineMaterialsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        // D8: a purchase order for what approved lines still lack - to a warehouse or to the kitchen.
        k.MapPost("/production-lines/purchase-order", async (CreateLinePurchaseOrderRequest r, HttpRequest http,
            ICommandHandler<CreateLinePurchaseOrderCommand, RequestPurchaseResult> handler, CancellationToken ct) =>
            (await RequestKeyHeader.SendAsync(http, key => handler.HandleAsync(new CreateLinePurchaseOrderCommand(r.LineIds ?? [], r.DestinationWarehouseId, r.FundId,
                r.SupplierId, r.PurchaseOrderId, r.RequestedDeliveryDate, r.Items, r.Notes, r.SendForApproval, key), ct))).Match(Results.Ok, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialRequests.Submit);
        k.MapPost("/production-lines/{id:guid}/purchase-order", async (Guid id, CreateLinePurchaseOrderRequest r, HttpRequest http,
            ICommandHandler<CreateLinePurchaseOrderCommand, RequestPurchaseResult> handler, CancellationToken ct) =>
            (await RequestKeyHeader.SendAsync(http, key => handler.HandleAsync(new CreateLinePurchaseOrderCommand([id], r.DestinationWarehouseId, r.FundId,
                r.SupplierId, r.PurchaseOrderId, r.RequestedDeliveryDate, r.Items, r.Notes, r.SendForApproval, key), ct))).Match(Results.Ok, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialRequests.Submit);

        // KOC: the other costs of one production line (labour, gas, ...), paid from the line's fund.
        k.MapGet("/production-lines/{id:guid}/other-costs", async (Guid id, IQueryHandler<GetLineOtherCostsQuery, IReadOnlyList<LineOtherCost>> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new GetLineOtherCostsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapPost("/production-lines/{id:guid}/other-costs", async (Guid id, LineOtherCostRequest r, HttpRequest http,
            ICommandHandler<AddLineOtherCostCommand, Guid> handler, CancellationToken ct) =>
            (await RequestKeyHeader.SendAsync(http, key => handler.HandleAsync(new AddLineOtherCostCommand(id, r.NameAr, r.UnitAmount, r.Quantity, r.Note, key), ct)))
                .Match(cid => Results.Created($"/api/kitchen/production-lines/{id}/other-costs/{cid}", new { id = cid }), p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Costing.Manage);
        k.MapPut("/production-lines/{id:guid}/other-costs/{costId:guid}", async (Guid id, Guid costId, LineOtherCostRequest r,
            ICommandHandler<UpdateLineOtherCostCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateLineOtherCostCommand(id, costId, r.NameAr, r.UnitAmount, r.Quantity, r.Note), ct))
                .Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Costing.Manage);
        k.MapDelete("/production-lines/{id:guid}/other-costs/{costId:guid}", async (Guid id, Guid costId, ICommandHandler<RemoveLineOtherCostCommand> handler,
            CancellationToken ct, string? reason = null) =>
            (await handler.HandleAsync(new RemoveLineOtherCostCommand(id, costId, reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Costing.Manage);
        k.MapGet("/other-cost-names", async (IQueryHandler<GetOtherCostNamesQuery, IReadOnlyList<string>> handler, CancellationToken ct, string? search = null) =>
            (await handler.HandleAsync(new GetOtherCostNamesQuery(search), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);

        // D4: the production settings - the default fund and warehouse a new line starts with.
        k.MapGet("/settings", async (IQueryHandler<GetProductionSettingsQuery, ProductionSettings> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProductionSettingsQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Settings.View);
        k.MapPut("/settings", async (UpdateProductionSettingsRequest r, ICommandHandler<UpdateProductionSettingsCommand, ProductionSettings> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateProductionSettingsCommand(r.DefaultFundId, r.DefaultWarehouseId), ct)).Match(Results.Ok, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Settings.Update);

        // KL-A6 «مخازن المطبخ»: the warehouses a production line may use.
        k.MapGet("/warehouses", async (IQueryHandler<GetKitchenWarehousesQuery, IReadOnlyList<KitchenWarehouseItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetKitchenWarehousesQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(KitchenPermissions.Settings.View, KitchenPermissions.Production.Create, KitchenPermissions.Purchases.Manage); // PO-6S: the PO page picks a kitchen warehouse
        k.MapPost("/warehouses", async (AddKitchenWarehouseRequest r, ICommandHandler<AddKitchenWarehouseCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new AddKitchenWarehouseCommand(r.WarehouseId, r.MakeDefault), ct)).Match(id => Results.Ok(new { id }), p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Settings.Update);
        k.MapDelete("/warehouses/{id:guid}", async (Guid id, ICommandHandler<RemoveKitchenWarehouseCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RemoveKitchenWarehouseCommand(id), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Settings.Update);
        k.MapPut("/warehouses/{id:guid}/default", async (Guid id, ICommandHandler<SetDefaultKitchenWarehouseCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetDefaultKitchenWarehouseCommand(id), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Settings.Update);

        // Material requests (SU-3), transfers (SU-2), the store (§C.6).
        k.MapGet("/material-requests", async (IQueryHandler<GetMaterialRequestsQuery, IReadOnlyList<MaterialRequestSummary>> handler, CancellationToken ct,
            Guid? lineId = null, string? status = null) =>
            (await handler.HandleAsync(new GetMaterialRequestsQuery(lineId, status), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialRequests.View);
        k.MapGet("/material-requests/{id:guid}", async (Guid id, IQueryHandler<GetMaterialRequestQuery, MaterialRequestSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMaterialRequestQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialRequests.View);
        k.MapPost("/material-requests/{id:guid}/cancel", async (Guid id, LineReasonRequest r, ICommandHandler<CancelMaterialRequestCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelMaterialRequestCommand(id, r.Reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialRequests.Cancel);
        k.MapGet("/transfers", async (IQueryHandler<GetKitchenTransfersQuery, IReadOnlyList<KitchenTransferItem>> handler, CancellationToken ct,
            Guid? lineId = null) =>
            (await handler.HandleAsync(new GetKitchenTransfersQuery(lineId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Deliveries.View);
        k.MapPost("/transfers/{docId:guid}/receive", async (Guid docId, ReceiveTransferRequest r, ICommandHandler<ReceiveKitchenTransferCommand, ReceiveTransferResult> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new ReceiveKitchenTransferCommand(docId, r.Lines, r.ShortfallReason), ct)).Match(Results.Ok, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Deliveries.Receive);
        // KD-4: receive a kitchen purchase order into the store - JSON, or multipart with "payload" (the same JSON) and an
        // optional "file" (the supplier's invoice, PDF / JPG / PNG, 10 MB).
        k.MapPost("/purchase-orders/{id:guid}/receive", async (Guid id, HttpRequest http, ICommandHandler<ReceiveKitchenPurchaseCommand, ReceiveTransferResult> handler,
            CancellationToken ct) =>
        {
            ReceivePurchaseRequest? body;
            byte[]? content = null;
            string? fileName = null;
            bool tooLarge = false;
            JsonSerializerOptions json = http.HttpContext.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
            if (http.HasFormContentType)
            {
                IFormCollection form = await http.ReadFormAsync(ct);
                string? payload = form["payload"];
                body = string.IsNullOrWhiteSpace(payload) ? null : JsonSerializer.Deserialize<ReceivePurchaseRequest>(payload, json);
                if (form.Files.GetFile("file") is { } file)
                {
                    content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), 10L * 1024 * 1024, ct);
                    tooLarge = content is null;
                    fileName = file.FileName;
                }
            }
            else
            {
                body = await http.ReadFromJsonAsync<ReceivePurchaseRequest>(json, ct);
            }

            return (await RequestKeyHeader.SendAsync(
                    http, key => handler.HandleAsync(new ReceiveKitchenPurchaseCommand(id, body?.Lines ?? [], body?.Notes, content, fileName, tooLarge, key), ct)))
                .Match(Results.Ok, p => p.ToProblem());
        }).RequirePermission(KitchenPermissions.Purchases.Receive).DisableAntiforgery();
        k.MapGet("/store", async (Guid? warehouseId, IQueryHandler<GetKitchenStoreQuery, KitchenStoreView> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetKitchenStoreQuery(warehouseId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Stock.View);
        k.MapGet("/store/items/{itemId:guid}", async (Guid itemId, Guid? warehouseId, IQueryHandler<GetKitchenStoreItemQuery, KitchenStoreItemMovements> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetKitchenStoreItemQuery(itemId, warehouseId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Stock.View);

        // Extras (§10.4, FR-017 on lines).
        k.MapGet("/extras", async (IQueryHandler<GetProductionExtrasQuery, IReadOnlyList<ProductionExtraSummary>> handler, CancellationToken ct,
            Guid? lineId = null, string? status = null) =>
            (await handler.HandleAsync(new GetProductionExtrasQuery(lineId, status), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.View);
        k.MapGet("/extras/preview", async (Guid lineId, Guid itemId, decimal quantity, IQueryHandler<PreviewProductionExtraQuery, ProductionExtraPreview> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new PreviewProductionExtraQuery(lineId, itemId, quantity), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.Create);
        k.MapGet("/extras/{id:guid}", async (Guid id, IQueryHandler<GetProductionExtraQuery, ProductionExtraSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProductionExtraQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.View);
        k.MapPost("/extras", async (CreateProductionExtraCommand command, HttpRequest http,
            ICommandHandler<CreateProductionExtraCommand, ProductionExtraCreated> handler, CancellationToken ct) =>
            (await RequestKeyHeader.SendAsync(http, key => handler.HandleAsync(command with { RequestKey = key }, ct)))
                .Match(x => Results.Created($"/api/kitchen/extras/{x.Id}", x), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.Create);
        k.MapPut("/extras/{id:guid}", async (Guid id, EditProductionExtraRequest r, ICommandHandler<EditProductionExtraCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new EditProductionExtraCommand(id, r.Quantity, r.Kind, r.ReasonCategory, r.ReasonText, r.Charge), ct))
                .Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.Create);
        k.MapPost("/extras/{id:guid}/cancel", async (Guid id, LineReasonRequest? r, ICommandHandler<CancelProductionExtraCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelProductionExtraCommand(id, r?.Reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.Cancel);
    }
}
