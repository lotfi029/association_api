using BuildingBlocks.Messaging;
using Inventory.Contracts.Warehouses;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

/// <summary>Inventory.Warehouses.View. Unscoped by design - the warehouse list itself is
/// administrative master data, not a keeper-scoped read (a keeper still needs to see every
/// warehouse's name to make sense of a transfer's destination, for instance); it is the STOCK/
/// TRANSACTION/etc. rows that are scoped, not the warehouse catalogue.</summary>
internal sealed class GetWarehousesHandler(InventoryDbContext db) : IQueryHandler<GetWarehousesQuery, IReadOnlyList<WarehouseSummary>>
{
    public async Task<Result<IReadOnlyList<WarehouseSummary>>> HandleAsync(GetWarehousesQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Warehouses.Warehouse> warehouses = db.Warehouses;
        if (!query.IncludeInactive)
        {
            warehouses = warehouses.Where(w => w.IsActive);
        }

        List<WarehouseSummary> summaries = await warehouses
            .OrderBy(w => w.Code).ThenBy(w => w.Id)
            .Select(w => new WarehouseSummary(
                w.Id, w.Code, w.NameAr, w.NameEn, w.WarehouseType.ToString(), w.Address, w.Notes, w.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<WarehouseSummary>>(summaries);
    }
}
