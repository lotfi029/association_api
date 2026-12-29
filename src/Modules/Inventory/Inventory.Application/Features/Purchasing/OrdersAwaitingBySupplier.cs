using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Purchasing;
using Inventory.Domain.Enums;
using Inventory.Domain.Purchasing;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Purchasing;

internal sealed class GetOrdersAwaitingBySupplierValidator : AbstractValidator<GetOrdersAwaitingBySupplierQuery>
{
    public GetOrdersAwaitingBySupplierValidator() =>
        RuleFor(q => q.SupplierIds).Must(ids => ids is { Count: > 0 and <= 100 }).WithMessage("حدد من مورد واحد إلى 100 مورد.");
}

/// <summary>association_docs#246: the last column of the suppliers page, one read for the rows on screen.</summary>
internal sealed class GetOrdersAwaitingBySupplierHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, IKitchenWarehouseReader kitchenWarehouses)
    : IQueryHandler<GetOrdersAwaitingBySupplierQuery, IReadOnlyList<SupplierOrdersAwaiting>>
{
    public async Task<Result<IReadOnlyList<SupplierOrdersAwaiting>>> HandleAsync(GetOrdersAwaitingBySupplierQuery query, CancellationToken ct = default)
    {
        Guid[] supplierIds = [.. query.SupplierIds!.Distinct()];
        IQueryable<PurchaseOrder> orders = PurchaseOrderReads.Seen(db, warehouseContext, currentUser, await kitchenWarehouses.GetIdsAsync(ct));
        var counts = await orders
            .Where(p => p.SupplierId != null && supplierIds.Contains(p.SupplierId.Value)
                && (p.Status == PurchaseOrderStatus.InProgress || p.Status == PurchaseOrderStatus.PartiallyReceived))
            .GroupBy(p => p.SupplierId!.Value)
            .Select(g => new { SupplierId = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<SupplierOrdersAwaiting>>([.. counts.Select(c => new SupplierOrdersAwaiting(c.SupplierId, c.Count))]);
    }
}
