using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Products;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

internal sealed class ProductEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder products = app.MapGroup("/api/inventory/products").WithTags("Inventory.Products");

        products.MapGet("/", async (
            IQueryHandler<GetProductsQuery, IReadOnlyList<ProductSummary>> handler, HttpContext http, CancellationToken ct,
            bool includeInactive = false, Guid? categoryId = null, int? page = null, int? pageSize = null, bool includeSubcategories = true) =>
        {
            Result<IReadOnlyList<ProductSummary>> result = await handler.HandleAsync(new GetProductsQuery(includeInactive, categoryId, page, pageSize, includeSubcategories), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Products.View, KitchenPermissions.Store.View);

        products.MapPost("/", async (
            CreateProductCommand command, ICommandHandler<CreateProductCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/products/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Products.Create);

        products.MapPut("/{id:guid}", async (
            Guid id, UpdateProductRequest request, ICommandHandler<UpdateProductCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new UpdateProductCommand(id, request.NameAr, request.CategoryId, request.UnitOfMeasureId, request.ShelfLifeDays, request.Description), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Products.Update);

        // LR (D5, D-L10): the «قابل للإعارة» toggle + default loan days; registerExisting turns the remaining stock into units.
        products.MapPut("/{id:guid}/lendable", async (
            Guid id, SetLendableRequest request, ICommandHandler<Inventory.Contracts.Lending.SetProductLendableCommand, Inventory.Contracts.Lending.ProductLendableResult> handler,
            CancellationToken ct) =>
        {
            Result<Inventory.Contracts.Lending.ProductLendableResult> result = await handler.HandleAsync(
                new Inventory.Contracts.Lending.SetProductLendableCommand(id, request.IsLendable, request.DefaultLoanDays, request.RegisterExisting), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Products.Update);

        products.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetProductActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetProductActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Products.ChangeStatus);

        products.MapGet("/{id:guid}/minimum-stock-levels", async (
            Guid id, IQueryHandler<GetMinimumStockLevelsQuery, IReadOnlyList<MinimumStockLevelItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<MinimumStockLevelItem>> result = await handler.HandleAsync(new GetMinimumStockLevelsQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Products.View);

        products.MapPut("/{id:guid}/minimum-stock-levels/{warehouseId:guid}", async (
            Guid id, Guid warehouseId, SetMinimumStockLevelRequest request, ICommandHandler<SetMinimumStockLevelCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetMinimumStockLevelCommand(id, warehouseId, request.MinimumQuantity), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Products.SetStockLevel);
    }

    private sealed record UpdateProductRequest(string NameAr, Guid CategoryId, Guid? UnitOfMeasureId, int? ShelfLifeDays, string? Description);

    private sealed record SetActiveRequest(bool IsActive);

    private sealed record SetMinimumStockLevelRequest(decimal MinimumQuantity);

    private sealed record SetLendableRequest(bool IsLendable, int? DefaultLoanDays, bool RegisterExisting = false);
}
