using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>D4 «إعدادات الإنتاج»: the default warehouse (optional) with its name. KL-A6: it is the default row of
/// «مخازن المطبخ». The settings row's own fund and warehouse columns are kept, unused (BR-007).</summary>
internal sealed class GetProductionSettingsHandler(KitchenDbContext db, IWarehouseDirectory warehouses)
    : IQueryHandler<GetProductionSettingsQuery, ProductionSettings>
{
    public async Task<Result<ProductionSettings>> HandleAsync(GetProductionSettingsQuery query, CancellationToken ct = default) =>
        await ProductionSettingsRead.CurrentAsync(db, warehouses, ct);
}

/// <summary>KL-A6: a given warehouse must be on «مخازن المطبخ» and becomes its default; a null one leaves the default as it is.</summary>
internal sealed class UpdateProductionSettingsHandler(KitchenDbContext db, IWarehouseDirectory warehouses)
    : ICommandHandler<UpdateProductionSettingsCommand, ProductionSettings>
{
    public async Task<Result<ProductionSettings>> HandleAsync(UpdateProductionSettingsCommand command, CancellationToken ct = default)
    {
        Result sources = await LineSources.CheckAsync(db, warehouses, command.DefaultWarehouseId, ct);
        if (sources.IsFailure)
        {
            return sources.Error;
        }

        if (command.DefaultWarehouseId is { } w)
        {
            await KitchenWarehouseList.MakeDefaultAsync(db, w, ct);
        }

        await db.SaveChangesAsync(ct);
        return await ProductionSettingsRead.CurrentAsync(db, warehouses, ct);
    }
}

internal static class ProductionSettingsRead
{
    public static async Task<ProductionSettings> CurrentAsync(KitchenDbContext db, IWarehouseDirectory warehouses, CancellationToken ct)
    {
        Guid? id = await db.KitchenWarehouses.AsNoTracking().Where(k => k.IsDefault).Select(k => (Guid?)k.WarehouseId).FirstOrDefaultAsync(ct);
        string? name = id is { } w ? (await warehouses.GetAllAsync("All", ct)).FirstOrDefault(x => x.Id == w)?.NameAr : null;
        return new ProductionSettings(id, name);
    }
}
