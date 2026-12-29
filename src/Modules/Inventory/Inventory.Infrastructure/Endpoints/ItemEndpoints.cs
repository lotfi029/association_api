using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Items;
using Inventory.Contracts.Ordering;
using Inventory.Domain.Errors;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>INV3 P2: items (plain, template, variant), their units and conversions, attributes, reorder levels. The
/// permission strings stay Inventory.Products.* / Units.* (never renamed, D8).</summary>
internal sealed class ItemEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder items = app.MapGroup("/api/inventory/items").WithTags("Inventory.Items");

        items.MapGet("/", async (
            IQueryHandler<GetItemsQuery, IReadOnlyList<ItemSummary>> handler, ICurrentUser user, HttpContext http, CancellationToken ct,
            string? search = null, Guid? groupId = null, string? kind = null, Guid? templateId = null, bool? lendable = null,
            bool includeInactive = false, bool includeSubgroups = true, int? page = null, int? pageSize = null, Guid[]? ids = null,
            bool belowMinimum = false, bool? active = null) =>
        {
            // association_docs#235: which items run low is a fact of the stock - the low-stock report's gate (AF-7).
            if (belowMinimum && !user.HasPermission(InventoryPermissions.Stock.View) && !user.HasPermission(InventoryPermissions.Reports.View))
            {
                return Result.Failure(ItemErrors.BelowMinimumNotPermitted).ToProblem();
            }

            Result<IReadOnlyList<ItemSummary>> result = await handler.HandleAsync(
                new GetItemsQuery(search, groupId, kind, templateId, lendable, includeInactive, includeSubgroups, page, pageSize, ids, belowMinimum, active), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Products.View);

        items.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetItemQuery, ItemDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetItemQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.View);

        // J (R2): the item's levels per warehouse - the stock-balance report's gate (AF-7), warehouse-scoped in the handler.
        items.MapGet("/{id:guid}/stock-levels", async (Guid id, IQueryHandler<GetItemStockLevelsQuery, IReadOnlyList<ItemStockLevel>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetItemStockLevelsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(InventoryPermissions.Stock.View, InventoryPermissions.Reports.View);

        // J (R4): what is linked to the item (counts only), warehouse-scoped in the handler.
        items.MapGet("/{id:guid}/connections", async (Guid id, IQueryHandler<GetItemConnectionsQuery, IReadOnlyList<ItemConnection>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetItemConnectionsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.View);

        items.MapPost("/", async (CreateItemCommand command, ICommandHandler<CreateItemCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/inventory/items/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.Create);

        items.MapPut("/{id:guid}", async (Guid id, UpdateItemRequest request, ICommandHandler<UpdateItemCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateItemCommand(id, request.NameAr, request.ItemGroupId, request.StockUomId, request.Description), ct))
                .Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.Update);

        items.MapPut("/{id:guid}/active", async (Guid id, SetActiveRequest request, ICommandHandler<SetItemActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetItemActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.ChangeStatus);

        items.MapPut("/{id:guid}/lendable", async (Guid id, SetLendableRequest request, ICommandHandler<SetItemLendableCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetItemLendableCommand(id, request.IsLendable, request.DefaultLoanDays), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.Update);

        items.MapGet("/{id:guid}/uoms", async (Guid id, IQueryHandler<GetItemUomsQuery, IReadOnlyList<ResolvableUom>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetItemUomsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            // KW2: a recipe ingredient takes a unit too, so whoever edits recipes reads an item's units (read-only master data).
            .RequireAnyPermission(InventoryPermissions.Products.View, KitchenPermissions.Meals.View);

        items.MapPost("/{id:guid}/uoms", async (Guid id, ItemUomRequest request, ICommandHandler<AddItemUomCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new AddItemUomCommand(id, request.UomId, request.Factor), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.Update);

        items.MapDelete("/{id:guid}/uoms/{uomId:guid}", async (Guid id, Guid uomId, ICommandHandler<RemoveItemUomCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RemoveItemUomCommand(id, uomId), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.Update);

        // ITEM-ATTR: attributes are added to, or removed from, an item at any time (a plain item becomes a template).
        items.MapPost("/{id:guid}/attributes", async (Guid id, ItemAttributeRequest request, ICommandHandler<AddItemAttributeCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new AddItemAttributeCommand(id, request.AttributeId), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.Update);

        items.MapDelete("/{id:guid}/attributes/{attributeId:guid}", async (Guid id, Guid attributeId, ICommandHandler<RemoveItemAttributeCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RemoveItemAttributeCommand(id, attributeId), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.Update);

        items.MapPost("/{id:guid}/variants/preview", async (
            Guid id, VariantValuesRequest request, IQueryHandler<PreviewVariantsQuery, IReadOnlyList<VariantPreviewRow>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new PreviewVariantsQuery(id, request.ValueIds ?? []), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.View);

        items.MapPost("/{id:guid}/variants", async (
            Guid id, CreateVariantsRequest request, ICommandHandler<CreateVariantsCommand, IReadOnlyList<Guid>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CreateVariantsCommand(id, request.Combos ?? []), ct)).Match(ids => Results.Ok(new { ids }), r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.Create);

        items.MapGet("/{id:guid}/reorder-levels", async (Guid id, IQueryHandler<GetReorderLevelsQuery, IReadOnlyList<ReorderLevelItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetReorderLevelsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.View);

        items.MapPut("/{id:guid}/reorder-levels", async (Guid id, ReorderLevelItem request, ICommandHandler<SetReorderLevelCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetReorderLevelCommand(id, request.WarehouseId, request.MinQty), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Products.SetStockLevel);

        RouteGroupBuilder attributes = app.MapGroup("/api/inventory/item-attributes").WithTags("Inventory.ItemAttributes");

        attributes.MapGet("/", async (IQueryHandler<GetItemAttributesQuery, IReadOnlyList<ItemAttributeSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
            (await handler.HandleAsync(new GetItemAttributesQuery(includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(InventoryPermissions.ItemAttributes.View, InventoryPermissions.Products.View);

        attributes.MapPost("/", async (CreateItemAttributeCommand command, ICommandHandler<CreateItemAttributeCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/inventory/item-attributes/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.ItemAttributes.Create);

        attributes.MapPut("/{id:guid}", async (Guid id, AttributeRequest request, ICommandHandler<UpdateItemAttributeCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateItemAttributeCommand(id, request.NameAr, request.IsActive, request.SortOrder, request.IsUnit), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.ItemAttributes.Update);

        attributes.MapPut("/reorder", async (IReadOnlyList<ReorderItem> items, ICommandHandler<ReorderLookupCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReorderLookupCommand("ItemAttributes", null, items), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.ItemAttributes.Update);

        attributes.MapPut("/{id:guid}/values/reorder", async (Guid id, IReadOnlyList<ReorderItem> items, ICommandHandler<ReorderLookupCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReorderLookupCommand("AttributeValues", id, items), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.ItemAttributes.Update);

        attributes.MapPost("/{id:guid}/values", async (Guid id, ValueRequest request, ICommandHandler<AddAttributeValueCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new AddAttributeValueCommand(id, request.Value, request.Code, request.SortOrder, request.UomId), ct))
                .Match(valueId => Results.Created($"/api/inventory/item-attributes/{id}/values/{valueId}", new { id = valueId }), r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.ItemAttributes.Create);

        attributes.MapPut("/{id:guid}/values/{valueId:guid}", async (
            Guid id, Guid valueId, ValueUpdateRequest request, ICommandHandler<UpdateAttributeValueCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateAttributeValueCommand(id, valueId, request.Value, request.Code, request.SortOrder, request.IsActive, request.UomId), ct))
                .Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.ItemAttributes.Update);

        RouteGroupBuilder conversions = app.MapGroup("/api/inventory/uom-conversions").WithTags("Inventory.Units");

        conversions.MapGet("/", async (IQueryHandler<GetUomConversionsQuery, IReadOnlyList<UomConversionItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetUomConversionsQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Units.View);

        conversions.MapGet("/test", async (
            Guid itemId, Guid uomId, IQueryHandler<TestUomConversionQuery, UomConversionTest> handler, CancellationToken ct, decimal? qty = null) =>
            (await handler.HandleAsync(new TestUomConversionQuery(itemId, uomId, qty), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(InventoryPermissions.Units.View, InventoryPermissions.Products.View);

        conversions.MapPost("/", async (CreateUomConversionCommand command, ICommandHandler<CreateUomConversionCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/inventory/uom-conversions/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Units.Create);

        conversions.MapPut("/{id:guid}", async (Guid id, FactorRequest request, ICommandHandler<UpdateUomConversionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateUomConversionCommand(id, request.Factor), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Units.Update);

        conversions.MapDelete("/{id:guid}", async (Guid id, ICommandHandler<DeleteUomConversionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new DeleteUomConversionCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Units.Update);
    }

    private sealed record UpdateItemRequest(string NameAr, Guid ItemGroupId, Guid StockUomId, string? Description);

    private sealed record SetActiveRequest(bool IsActive);

    private sealed record SetLendableRequest(bool IsLendable, int? DefaultLoanDays);

    private sealed record ItemUomRequest(Guid UomId, decimal Factor);

    private sealed record ItemAttributeRequest(Guid AttributeId);

    private sealed record VariantValuesRequest(IReadOnlyList<Guid>? ValueIds);

    private sealed record CreateVariantsRequest(IReadOnlyList<IReadOnlyList<Guid>>? Combos);

    private sealed record AttributeRequest(string NameAr, bool IsActive, int? SortOrder = null, bool? IsUnit = null);

    private sealed record ValueRequest(string Value, string Code, int SortOrder, Guid? UomId = null);

    private sealed record ValueUpdateRequest(string Value, string Code, int SortOrder, bool IsActive, Guid? UomId = null);

    private sealed record FactorRequest(decimal Factor);
}
