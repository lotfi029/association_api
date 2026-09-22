using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Suppliers;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Suppliers;

internal sealed class GetSupplierProductsBySupplierValidator : AbstractValidator<GetSupplierProductsBySupplierQuery>
{
    public GetSupplierProductsBySupplierValidator() => RuleFor(q => q.SupplierId).NotEmpty();
}

/// <summary>Inventory.SupplierProducts.View - "what does this supplier supply" (design doc §3).</summary>
internal sealed class GetSupplierProductsBySupplierHandler(InventoryDbContext db)
    : IQueryHandler<GetSupplierProductsBySupplierQuery, IReadOnlyList<SupplierProductItem>>
{
    public async Task<Result<IReadOnlyList<SupplierProductItem>>> HandleAsync(GetSupplierProductsBySupplierQuery query, CancellationToken ct = default)
    {
        List<SupplierProductItem> items = await db.SupplierProducts
            .Where(sp => sp.SupplierId == query.SupplierId && sp.IsActive)
            .Select(sp => new SupplierProductItem(
                sp.Id, sp.SupplierId, sp.ProductId, sp.SupplierSku, sp.LastKnownUnitValue, sp.IsPreferred, sp.Notes, sp.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<SupplierProductItem>>(items);
    }
}

internal sealed class GetSupplierProductsByProductValidator : AbstractValidator<GetSupplierProductsByProductQuery>
{
    public GetSupplierProductsByProductValidator() => RuleFor(q => q.ProductId).NotEmpty();
}

/// <summary>Inventory.SupplierProducts.View - "who supplies this product" (design doc §3).</summary>
internal sealed class GetSupplierProductsByProductHandler(InventoryDbContext db)
    : IQueryHandler<GetSupplierProductsByProductQuery, IReadOnlyList<SupplierProductItem>>
{
    public async Task<Result<IReadOnlyList<SupplierProductItem>>> HandleAsync(GetSupplierProductsByProductQuery query, CancellationToken ct = default)
    {
        List<SupplierProductItem> items = await db.SupplierProducts
            .Where(sp => sp.ProductId == query.ProductId && sp.IsActive)
            .Select(sp => new SupplierProductItem(
                sp.Id, sp.SupplierId, sp.ProductId, sp.SupplierSku, sp.LastKnownUnitValue, sp.IsPreferred, sp.Notes, sp.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<SupplierProductItem>>(items);
    }
}
