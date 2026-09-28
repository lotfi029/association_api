using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Kitchen.Contracts.Lookups;
using SharedKernel;

namespace Kitchen.Application.Features.Lookups;

/// <summary>Kitchen.Kitchens.View (G1) - lets a Cook, who holds no <c>Inventory.Warehouses.*</c>
/// permission, resolve warehouse names. Unfiltered - both active and inactive; the client greys out
/// inactive rows using <see cref="WarehouseLookupItem.IsActive"/>.</summary>
internal sealed class GetWarehouseLookupHandler(IWarehouseDirectory warehouseDirectory)
    : IQueryHandler<GetWarehouseLookupQuery, IReadOnlyList<WarehouseLookupItem>>
{
    public async Task<Result<IReadOnlyList<WarehouseLookupItem>>> HandleAsync(GetWarehouseLookupQuery query, CancellationToken ct = default)
    {
        // KS-A1 (S2): Main by default; kind=Kitchen lists the kitchen stores.
        IReadOnlyList<WarehouseRef> warehouses = await warehouseDirectory.GetAllAsync(query.Kind, ct);

        List<WarehouseLookupItem> items = [.. warehouses.Select(w => new WarehouseLookupItem(w.Id, w.Code, w.NameAr, w.IsActive, w.KitchenId))];

        return Result.Success<IReadOnlyList<WarehouseLookupItem>>(items);
    }
}
