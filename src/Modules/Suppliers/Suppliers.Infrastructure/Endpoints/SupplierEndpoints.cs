using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;
using Suppliers.Contracts;

namespace Suppliers.Infrastructure.Endpoints;

/// <summary>split-sup-ben Phase 3/D-SPL-3, plan §6: new top-level routes replacing the old
/// <c>/api/inventory/suppliers</c>/<c>/api/inventory/supplier-products</c> - methods, request/
/// response bodies and permission gates are byte-identical to Inventory's own original.</summary>
internal sealed class SupplierEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder suppliers = app.MapGroup("/api/suppliers").WithTags("Suppliers");

        suppliers.MapGet("/", async (
            IQueryHandler<GetSuppliersQuery, IReadOnlyList<SupplierSummary>> handler, HttpContext http, CancellationToken ct,
            bool includeInactive = false, string? supplierType = null, int? page = null, int? pageSize = null, string? search = null, bool? active = null) =>
        {
            Result<IReadOnlyList<SupplierSummary>> result = await handler.HandleAsync(
                new GetSuppliersQuery(includeInactive, supplierType, page, pageSize, search, active), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.Suppliers.View); // FIX-3 (C8): the full record (phones, tax numbers) - Inventory only again

        // FIX-3 (C8, rev R14): the kitchen screens' picker - id, name, type, active; nothing else.
        suppliers.MapGet("/lookup", async (
            IQueryHandler<GetSupplierLookupQuery, IReadOnlyList<SupplierLookupItem>> handler, CancellationToken ct,
            string? search = null, Guid[]? ids = null, string? type = null, bool activeOnly = true, string? feature = null) =>
        {
            Result<IReadOnlyList<SupplierLookupItem>> result = await handler.HandleAsync(new GetSupplierLookupQuery(search, ids, type, activeOnly, feature), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(LookupReaders);

        // PNK D13: the supplier types and their rules - read by every picker's reader, managed by Suppliers.Update.
        suppliers.MapGet("/types", async (
            IQueryHandler<GetSupplierTypesQuery, IReadOnlyList<SupplierTypeItem>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<SupplierTypeItem>> result = await handler.HandleAsync(new GetSupplierTypesQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(LookupReaders);

        suppliers.MapPost("/types", async (
            CreateSupplierTypeCommand command, ICommandHandler<CreateSupplierTypeCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/suppliers/types/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.Suppliers.Update);

        suppliers.MapPut("/types/{id:guid}", async (
            Guid id, UpdateTypeRequest request, ICommandHandler<UpdateSupplierTypeCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateSupplierTypeCommand(id, request.NameAr, request.SortOrder), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.Suppliers.Update);

        suppliers.MapPut("/types/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetSupplierTypeActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetSupplierTypeActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.Suppliers.Update);

        suppliers.MapPut("/types/reorder", async (
            ReorderSupplierTypesCommand command, ICommandHandler<ReorderSupplierTypesCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(command, ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.Suppliers.Update);

        suppliers.MapGet("/type-rules", async (
            IQueryHandler<GetSupplierTypeRulesQuery, IReadOnlyList<SupplierTypeRuleItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<SupplierTypeRuleItem>> result = await handler.HandleAsync(new GetSupplierTypeRulesQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(LookupReaders);

        suppliers.MapPut("/type-rules/{feature}", async (
            string feature, RuleRequest request, ICommandHandler<SetSupplierTypeRuleCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetSupplierTypeRuleCommand(feature, request.SupplierTypeIds ?? []), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.Suppliers.Update);



        suppliers.MapPost("/", async (
            CreateSupplierCommand command, ICommandHandler<CreateSupplierCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/suppliers/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.Suppliers.Create);

        suppliers.MapPut("/{id:guid}", async (
            Guid id, UpdateSupplierRequest request, ICommandHandler<UpdateSupplierCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateSupplierCommand(
                id, request.NameAr, request.SupplierType, request.Phone, request.Email,
                request.Address, request.ContactPerson, request.TaxNumber, request.Notes, request.SupplierTypeId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.Suppliers.Update);

        suppliers.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetSupplierActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetSupplierActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.Suppliers.ChangeStatus);

        suppliers.MapGet("/{id:guid}/products", async (
            Guid id, IQueryHandler<GetSupplierProductsBySupplierQuery, IReadOnlyList<SupplierProductItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<SupplierProductItem>> result = await handler.HandleAsync(new GetSupplierProductsBySupplierQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.SupplierProducts.View);

        RouteGroupBuilder supplierProducts = app.MapGroup("/api/supplier-products").WithTags("Suppliers");

        supplierProducts.MapGet("/by-product/{productId:guid}", async (
            Guid productId, IQueryHandler<GetSupplierProductsByProductQuery, IReadOnlyList<SupplierProductItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<SupplierProductItem>> result = await handler.HandleAsync(new GetSupplierProductsByProductQuery(productId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.SupplierProducts.View);

        supplierProducts.MapPost("/", async (
            LinkSupplierProductCommand command, ICommandHandler<LinkSupplierProductCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/supplier-products/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.SupplierProducts.Link);

        supplierProducts.MapDelete("/{id:guid}", async (
            Guid id, ICommandHandler<UnlinkSupplierProductCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UnlinkSupplierProductCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.SupplierProducts.Unlink);

        supplierProducts.MapPut("/{id:guid}/preferred", async (
            Guid id, ICommandHandler<SetPreferredSupplierCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetPreferredSupplierCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(SuppliersPermissions.SupplierProducts.SetPreferred);
    }

    private static readonly string[] LookupReaders =
    [
        SuppliersPermissions.Suppliers.View, KitchenPermissions.Store.View,
        // KPW: the kitchen picks a request's default supplier and its purchase order's supplier.
        KitchenPermissions.Production.Create,
        // MSP: the donor picker on a meal distribution to sponsors, and the sponsor names on its lines.
        KitchenPermissions.MealDistributions.Create, KitchenPermissions.MealDistributions.View,
        // Finance F6: the vendor/payee picker on an expense and (SPN) the sponsor picker on a sponsorship - the lookup's
        // four fields only; the full record (phones, tax numbers) stays behind Suppliers.View.
        FinancePermissions.Transactions.Create, global::Beneficiaries.Contracts.BeneficiariesPermissions.Sponsorships.View
    ];

    private sealed record UpdateSupplierRequest(
        string NameAr, string? SupplierType, string? Phone, string? Email,
        string? Address, string? ContactPerson, string? TaxNumber, string? Notes, Guid? SupplierTypeId = null);

    private sealed record UpdateTypeRequest(string NameAr, int SortOrder);

    private sealed record RuleRequest(IReadOnlyList<Guid>? SupplierTypeIds);

    private sealed record SetActiveRequest(bool IsActive);
}
