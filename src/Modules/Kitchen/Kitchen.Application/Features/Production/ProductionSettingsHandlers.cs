using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using Inventory.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Settings;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>D4 «إعدادات الإنتاج»: the default fund and warehouse (each optional), with their names. KL-A6: the default warehouse
/// is the default row of «مخازن المطبخ» (the settings column is kept, unused - BR-007).</summary>
internal sealed class GetProductionSettingsHandler(KitchenDbContext db, IFundDirectory funds, IWarehouseDirectory warehouses)
    : IQueryHandler<GetProductionSettingsQuery, ProductionSettings>
{
    public async Task<Result<ProductionSettings>> HandleAsync(GetProductionSettingsQuery query, CancellationToken ct = default)
    {
        ProductionSetting? settings = await db.ProductionSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == ProductionSetting.SingletonId, ct);
        return await ProductionSettingsRead.ToContractAsync(settings?.DefaultFundId, await ProductionSettingsRead.DefaultWarehouseAsync(db, ct), funds, warehouses, ct);
    }
}

/// <summary>D4: sets the default fund (null clears it). KL-A6: a given warehouse must be on «مخازن المطبخ» and becomes its
/// default; a null warehouse leaves the list's default as it is.</summary>
internal sealed class UpdateProductionSettingsHandler(KitchenDbContext db, IFundDirectory funds, IWarehouseDirectory warehouses)
    : ICommandHandler<UpdateProductionSettingsCommand, ProductionSettings>
{
    public async Task<Result<ProductionSettings>> HandleAsync(UpdateProductionSettingsCommand command, CancellationToken ct = default)
    {
        Result sources = await LineSources.CheckAsync(db, funds, warehouses, command.DefaultFundId, command.DefaultWarehouseId, ct);
        if (sources.IsFailure)
        {
            return sources.Error;
        }

        ProductionSetting? settings = await db.ProductionSettings.FirstOrDefaultAsync(s => s.Id == ProductionSetting.SingletonId, ct);
        if (settings is null)
        {
            settings = ProductionSetting.New();
            db.ProductionSettings.Add(settings);
        }

        settings.Set(command.DefaultFundId, settings.DefaultWarehouseId);
        if (command.DefaultWarehouseId is { } w)
        {
            await KitchenWarehouseList.MakeDefaultAsync(db, w, ct);
        }

        await db.SaveChangesAsync(ct);
        return await ProductionSettingsRead.ToContractAsync(settings.DefaultFundId, await ProductionSettingsRead.DefaultWarehouseAsync(db, ct), funds, warehouses, ct);
    }
}

internal static class ProductionSettingsRead
{
    public static Task<Guid?> DefaultWarehouseAsync(KitchenDbContext db, CancellationToken ct) =>
        db.KitchenWarehouses.AsNoTracking().Where(k => k.IsDefault).Select(k => (Guid?)k.WarehouseId).FirstOrDefaultAsync(ct);

    public static async Task<ProductionSettings> ToContractAsync(
        Guid? fundId, Guid? warehouseId, IFundDirectory funds, IWarehouseDirectory warehouses, CancellationToken ct)
    {
        string? fundName = fundId is { } f ? (await funds.GetAsync([f], ct)).FirstOrDefault(x => x.Id == f)?.NameAr : null;
        string? warehouseName = warehouseId is { } w ? (await warehouses.GetAllAsync("All", ct)).FirstOrDefault(x => x.Id == w)?.NameAr : null;
        return new ProductionSettings(fundId, fundName, warehouseId, warehouseName);
    }
}
