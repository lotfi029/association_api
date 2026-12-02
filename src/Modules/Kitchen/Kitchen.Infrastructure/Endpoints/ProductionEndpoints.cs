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

        // Requests (PQ-1, PQ-5, PQ-7, PQ-8).
        k.MapGet("/production-requests", async (IQueryHandler<GetProductionRequestsQuery, IReadOnlyList<ProductionRequestSummary>> handler, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, string? status = null, string? search = null) =>
            (await handler.HandleAsync(new GetProductionRequestsQuery(kitchenId, seasonId, status, search), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapGet("/production-requests/{id:guid}", async (Guid id, IQueryHandler<GetProductionRequestQuery, ProductionRequestDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProductionRequestQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        // KD-1: the request's materials (available / missing / price) - before approval too.
        k.MapGet("/production-requests/{id:guid}/materials", async (Guid id, IQueryHandler<GetRequestMaterialsQuery, RequestMaterials> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetRequestMaterialsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        // KD-5: the request's own prices and its cost sheet.
        k.MapPut("/production-requests/{id:guid}/prices/{itemId:guid}", async (Guid id, Guid itemId, SetRequestPriceRequest r,
            ICommandHandler<SetRequestPriceCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetRequestPriceCommand(id, itemId, r.Price, r.Note), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Costing.Manage);
        k.MapDelete("/production-requests/{id:guid}/prices/{itemId:guid}", async (Guid id, Guid itemId, ICommandHandler<RemoveRequestPriceCommand> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new RemoveRequestPriceCommand(id, itemId), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Costing.Manage);
        k.MapGet("/production-requests/{id:guid}/cost-sheet", async (Guid id, IQueryHandler<GetRequestCostSheetQuery, RequestCostSheet> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetRequestCostSheetQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        // KOC: the request's other costs (labour, gas, ...), each paid from the Kitchen fund.
        k.MapGet("/production-requests/{id:guid}/other-costs", async (Guid id, IQueryHandler<GetRequestOtherCostsQuery, IReadOnlyList<RequestOtherCost>> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new GetRequestOtherCostsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapPost("/production-requests/{id:guid}/other-costs", async (Guid id, OtherCostRequest r, ICommandHandler<AddRequestOtherCostCommand, Guid> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new AddRequestOtherCostCommand(id, r.LineId, r.NameAr, r.UnitAmount, r.Quantity, r.Note), ct))
                .Match(cid => Results.Created($"/api/kitchen/production-requests/{id}/other-costs/{cid}", new { id = cid }), p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Costing.Manage);
        k.MapPut("/production-requests/{id:guid}/other-costs/{costId:guid}", async (Guid id, Guid costId, OtherCostRequest r,
            ICommandHandler<UpdateRequestOtherCostCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateRequestOtherCostCommand(id, costId, r.LineId, r.NameAr, r.UnitAmount, r.Quantity, r.Note), ct))
                .Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Costing.Manage);
        k.MapDelete("/production-requests/{id:guid}/other-costs/{costId:guid}", async (Guid id, Guid costId, ICommandHandler<RemoveRequestOtherCostCommand> handler,
            CancellationToken ct, string? reason = null) =>
            (await handler.HandleAsync(new RemoveRequestOtherCostCommand(id, costId, reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Costing.Manage);
        // KPW: the other costs of one production line.
        k.MapGet("/production-lines/{id:guid}/other-costs", async (Guid id, IQueryHandler<GetLineOtherCostsQuery, IReadOnlyList<RequestOtherCost>> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new GetLineOtherCostsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapPost("/production-lines/{id:guid}/other-costs", async (Guid id, LineOtherCostRequest r, ICommandHandler<AddLineOtherCostCommand, Guid> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new AddLineOtherCostCommand(id, r.NameAr, r.UnitAmount, r.Quantity, r.Note), ct))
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
        k.MapGet("/other-cost-names", async (IQueryHandler<GetOtherCostNamesQuery, IReadOnlyList<string>> handler, CancellationToken ct,
            Guid? kitchenId = null, string? search = null) =>
            (await handler.HandleAsync(new GetOtherCostNamesQuery(kitchenId, search), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        // KD-6: the request's timeline and the Kitchen fund.
        k.MapGet("/production-requests/{id:guid}/timeline", async (Guid id, IQueryHandler<GetRequestTimelineQuery, RequestTimeline> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetRequestTimelineQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapGet("/fund", async (Guid kitchenId, IQueryHandler<GetKitchenFundQuery, KitchenFundSummary> handler, CancellationToken ct, Guid? seasonId = null) =>
            (await handler.HandleAsync(new GetKitchenFundQuery(kitchenId, seasonId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Costing.View);
        k.MapPost("/production-requests", async (CreateProductionRequestCommand command, ICommandHandler<CreateProductionRequestCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/kitchen/production-requests/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapPut("/production-requests/{id:guid}", async (Guid id, UpdateProductionRequestRequest r, ICommandHandler<UpdateProductionRequestCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateProductionRequestCommand(id, r.SponsorSupplierId, r.RequestedOn, r.PeriodFrom, r.PeriodTo, r.ResponsibleEmployeeId, r.Notes, r.NameAr, r.SupplierId), ct))
                .Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapPost("/production-requests/{id:guid}/lines", async (Guid id, NewProductionLine line, ICommandHandler<AddProductionLineCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new AddProductionLineCommand(id, line), ct)).Match(lid => Results.Created($"/api/kitchen/production-lines/{lid}", new { id = lid }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapPost("/production-requests/{id:guid}/approve", async (Guid id, ICommandHandler<ApproveProductionRequestCommand, IReadOnlyList<LineSupplyPlan>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ApproveProductionRequestCommand(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapPost("/production-requests/{id:guid}/request-materials", async (Guid id, RequestLineMaterialsRequest r,
            ICommandHandler<RequestRequestMaterialsCommand, IReadOnlyList<MaterialRequestSummary>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RequestRequestMaterialsCommand(id, r.SourceWarehouseId, r.Purchase, r.RequestedDeliveryDate, r.Notes), ct))
                .Match(Results.Ok, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialRequests.Submit);

        // KPW (owner decision 3): buy what the chosen approved lines lack - a new Draft PO, or lines added to one.
        k.MapPost("/production-requests/{id:guid}/purchase-order", async (Guid id, CreateRequestPurchaseOrderRequest r,
            ICommandHandler<CreateRequestPurchaseOrderCommand, RequestPurchaseResult> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CreateRequestPurchaseOrderCommand(id, r.LineIds, r.SupplierId, r.PurchaseOrderId), ct))
                .Match(Results.Ok, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialRequests.Submit);

        // Lines (PQ-2, PQ-3, PQ-9, PQ-12).
        k.MapGet("/production-lines", async (IQueryHandler<GetProductionLinesQuery, IReadOnlyList<ProductionLineSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, string? status = null, DateOnly? from = null,
            DateOnly? to = null, int? page = null, int? pageSize = null, string? search = null) =>
            (await handler.HandleAsync(new GetProductionLinesQuery(kitchenId, seasonId, mealId, status, from, to, page, pageSize, search), ct))
                .Match(l => ListResults.Ok(l, http), e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);

        k.MapGet("/production-lines/names", async (Guid[] ids, IQueryHandler<GetProductionLineNamesQuery, IReadOnlyList<ProductionLineName>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProductionLineNamesQuery(ids), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);

        // K-R0 (kitchen redesign): the lines list's status chips and the production board.
        k.MapGet("/production-lines/facets", async (IQueryHandler<GetProductionLineFacetsQuery, ProductionLineFacets> handler, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, string? status = null, DateOnly? from = null,
            DateOnly? to = null, string? search = null) =>
            (await handler.HandleAsync(new GetProductionLineFacetsQuery(new GetProductionLinesQuery(kitchenId, seasonId, mealId, status, from, to, null, null, search)), ct))
                .Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapGet("/board", async (IQueryHandler<GetKitchenBoardQuery, KitchenBoard> handler, CancellationToken ct, Guid? kitchenId = null, DateOnly? date = null) =>
            (await handler.HandleAsync(new GetKitchenBoardQuery(kitchenId, date), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapGet("/production-lines/{id:guid}", async (Guid id, IQueryHandler<GetProductionLineQuery, ProductionLineDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProductionLineQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapPut("/production-lines/{id:guid}", async (Guid id, UpdateProductionLineRequest r, ICommandHandler<UpdateProductionLineCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateProductionLineCommand(id, r.Servings, r.PlannedDate, r.RecipeVersionId), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapPut("/production-lines/{id:guid}/name", async (Guid id, RenameProductionLineRequest r, ICommandHandler<RenameProductionLineCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RenameProductionLineCommand(id, r.NameAr), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapPut("/production-lines/{id:guid}/sponsor", async (Guid id, SetLineSponsorRequest r, ICommandHandler<SetLineSponsorCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetLineSponsorCommand(id, r.SponsorSupplierId), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Create);
        k.MapPost("/production-lines/{id:guid}/cancel", async (Guid id, LineReasonRequest r, ICommandHandler<CancelProductionLineCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelProductionLineCommand(id, r.Reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Cancel);
        k.MapGet("/production-lines/{id:guid}/supply-plan", async (Guid id, IQueryHandler<GetSupplyPlanQuery, LineSupplyPlan> handler, CancellationToken ct,
            Guid? sourceWarehouseId = null) =>
            (await handler.HandleAsync(new GetSupplyPlanQuery(id, sourceWarehouseId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapPost("/production-lines/{id:guid}/request-materials", async (Guid id, RequestLineMaterialsRequest r,
            ICommandHandler<RequestLineMaterialsCommand, MaterialRequestSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RequestLineMaterialsCommand(id, r.SourceWarehouseId, r.Purchase, r.RequestedDeliveryDate, r.Notes), ct))
                .Match(Results.Ok, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialRequests.Submit);

        // Material requests (SU-3), transfers (SU-2), the store (§C.6).
        k.MapGet("/material-requests", async (IQueryHandler<GetMaterialRequestsQuery, IReadOnlyList<MaterialRequestSummary>> handler, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? lineId = null, string? status = null) =>
            (await handler.HandleAsync(new GetMaterialRequestsQuery(kitchenId, seasonId, lineId, status), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialRequests.View);
        k.MapGet("/material-requests/{id:guid}", async (Guid id, IQueryHandler<GetMaterialRequestQuery, MaterialRequestSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMaterialRequestQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialRequests.View);
        k.MapPost("/material-requests/{id:guid}/cancel", async (Guid id, LineReasonRequest r, ICommandHandler<CancelMaterialRequestCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelMaterialRequestCommand(id, r.Reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialRequests.Cancel);
        k.MapGet("/transfers", async (IQueryHandler<GetKitchenTransfersQuery, IReadOnlyList<KitchenTransferItem>> handler, CancellationToken ct,
            Guid? kitchenId = null, Guid? lineId = null) =>
            (await handler.HandleAsync(new GetKitchenTransfersQuery(kitchenId, lineId), ct)).Match(Results.Ok, r => r.ToProblem()))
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

            return (await handler.HandleAsync(new ReceiveKitchenPurchaseCommand(id, body?.Lines ?? [], body?.Notes, content, fileName, tooLarge), ct))
                .Match(Results.Ok, p => p.ToProblem());
        }).RequirePermission(KitchenPermissions.Purchases.Receive).DisableAntiforgery();
        k.MapGet("/store", async (Guid kitchenId, IQueryHandler<GetKitchenStoreQuery, KitchenStoreView> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetKitchenStoreQuery(kitchenId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Stock.View);
        k.MapGet("/store/items/{itemId:guid}", async (Guid itemId, Guid kitchenId, IQueryHandler<GetKitchenStoreItemQuery, KitchenStoreItemMovements> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetKitchenStoreItemQuery(kitchenId, itemId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Stock.View);

        // Extras (§10.4, FR-017 on lines).
        k.MapGet("/extras", async (IQueryHandler<GetProductionExtrasQuery, IReadOnlyList<ProductionExtraSummary>> handler, CancellationToken ct,
            Guid? kitchenId = null, Guid? lineId = null, string? status = null) =>
            (await handler.HandleAsync(new GetProductionExtrasQuery(kitchenId, lineId, status), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.View);
        k.MapGet("/extras/badge", async (IQueryHandler<GetProductionExtraBadgeQuery, ProductionExtraBadge> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProductionExtraBadgeQuery(), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.View);
        k.MapGet("/extras/preview", async (Guid lineId, Guid itemId, decimal quantity, IQueryHandler<PreviewProductionExtraQuery, ProductionExtraPreview> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new PreviewProductionExtraQuery(lineId, itemId, quantity), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.Create);
        k.MapGet("/extras/{id:guid}", async (Guid id, IQueryHandler<GetProductionExtraQuery, ProductionExtraSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProductionExtraQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.View);
        k.MapPost("/extras", async (CreateProductionExtraCommand command, ICommandHandler<CreateProductionExtraCommand, ProductionExtraCreated> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(x => Results.Created($"/api/kitchen/extras/{x.Id}", x), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.Create);
        k.MapPost("/extras/{id:guid}/approve", async (Guid id, ExtraNoteRequest r, ICommandHandler<ApproveProductionExtraCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ApproveProductionExtraCommand(id, r.Note), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.Approve);
        k.MapPost("/extras/{id:guid}/reject", async (Guid id, ExtraNoteRequest r, ICommandHandler<RejectProductionExtraCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RejectProductionExtraCommand(id, r.Note), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.Approve);
        k.MapPost("/extras/{id:guid}/cancel", async (Guid id, LineReasonRequest r, ICommandHandler<CancelProductionExtraCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelProductionExtraCommand(id, r.Reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Extras.Cancel);
    }
}
