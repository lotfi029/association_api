using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Suppliers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

internal sealed class SupplierEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder suppliers = app.MapGroup("/api/inventory/suppliers").WithTags("Inventory.Suppliers");

        suppliers.MapGet("/", async (
            IQueryHandler<GetSuppliersQuery, IReadOnlyList<SupplierSummary>> handler, CancellationToken ct,
            bool includeInactive = false, string? supplierType = null) =>
        {
            Result<IReadOnlyList<SupplierSummary>> result = await handler.HandleAsync(new GetSuppliersQuery(includeInactive, supplierType), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Suppliers.View);

        suppliers.MapPost("/", async (
            CreateSupplierCommand command, ICommandHandler<CreateSupplierCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/suppliers/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Suppliers.Create);

        suppliers.MapPut("/{id:guid}", async (
            Guid id, UpdateSupplierRequest request, ICommandHandler<UpdateSupplierCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateSupplierCommand(
                id, request.NameAr, request.NameEn, request.SupplierType, request.Phone, request.Email,
                request.Address, request.ContactPerson, request.TaxNumber, request.Notes), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Suppliers.Update);

        suppliers.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetSupplierActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetSupplierActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Suppliers.ChangeStatus);

        suppliers.MapGet("/{id:guid}/products", async (
            Guid id, IQueryHandler<GetSupplierProductsBySupplierQuery, IReadOnlyList<SupplierProductItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<SupplierProductItem>> result = await handler.HandleAsync(new GetSupplierProductsBySupplierQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.SupplierProducts.View);

        RouteGroupBuilder supplierProducts = app.MapGroup("/api/inventory/supplier-products").WithTags("Inventory.SupplierProducts");

        supplierProducts.MapGet("/by-product/{productId:guid}", async (
            Guid productId, IQueryHandler<GetSupplierProductsByProductQuery, IReadOnlyList<SupplierProductItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<SupplierProductItem>> result = await handler.HandleAsync(new GetSupplierProductsByProductQuery(productId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.SupplierProducts.View);

        supplierProducts.MapPost("/", async (
            LinkSupplierProductCommand command, ICommandHandler<LinkSupplierProductCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/supplier-products/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.SupplierProducts.Link);

        supplierProducts.MapDelete("/{id:guid}", async (
            Guid id, ICommandHandler<UnlinkSupplierProductCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UnlinkSupplierProductCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.SupplierProducts.Unlink);

        supplierProducts.MapPut("/{id:guid}/preferred", async (
            Guid id, ICommandHandler<SetPreferredSupplierCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetPreferredSupplierCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.SupplierProducts.SetPreferred);
    }

    private sealed record UpdateSupplierRequest(
        string NameAr, string? NameEn, string SupplierType, string? Phone, string? Email,
        string? Address, string? ContactPerson, string? TaxNumber, string? Notes);

    private sealed record SetActiveRequest(bool IsActive);
}
