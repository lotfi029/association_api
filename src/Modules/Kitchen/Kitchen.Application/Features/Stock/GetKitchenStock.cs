using BuildingBlocks;
using BuildingBlocks.Messaging;
using Kitchen.Contracts;
using Kitchen.Contracts.Stock;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Stock;

/// <summary>Kitchen.Stock.View. Scoped via <see cref="KitchenScopeExtensions.ApplyKitchenScope(IQueryable{Domain.Stock.KitchenStock}, IKitchenContext)"/> -
/// K2's own minimal slice, proving the scope mechanism against a real HTTP round trip. An explicit
/// <see cref="GetKitchenStockQuery.KitchenId"/> narrows further within the caller's own scope,
/// never around it, matching Inventory's own plan §2.7 convention. K6's own addition: an
/// <see cref="KitchenStockItem.IsExpired"/> flag (R7), computed against
/// <see cref="OrganizationCalendar.Today"/>, never filtered out server-side - an expired row still
/// belongs on hand, just flagged.</summary>
internal sealed class GetKitchenStockHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : IQueryHandler<GetKitchenStockQuery, IReadOnlyList<KitchenStockItem>>
{
    public async Task<Result<IReadOnlyList<KitchenStockItem>>> HandleAsync(GetKitchenStockQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Stock.KitchenStock> stock = db.KitchenStock.ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } kitchenId)
        {
            stock = stock.Where(s => s.KitchenId == kitchenId);
        }

        DateOnly asOf = OrganizationCalendar.Today(timeProvider);

        var rows = await stock
            .OrderBy(s => s.KitchenId).ThenBy(s => s.ProductId).ThenBy(s => s.SourceBatchId).ThenBy(s => s.WarehouseId)
            .Select(s => new { s.KitchenId, s.ProductId, s.SourceBatchId, s.WarehouseId, s.Quantity, s.BatchNumber, s.ExpiryDate })
            .ToListAsync(ct);

        List<KitchenStockItem> items = [.. rows.Select(s => new KitchenStockItem(
            s.KitchenId, s.ProductId, s.SourceBatchId, s.WarehouseId, s.Quantity, s.BatchNumber, s.ExpiryDate,
            s.ExpiryDate is { } expiry && expiry < asOf))];

        return Result.Success<IReadOnlyList<KitchenStockItem>>(items);
    }
}
