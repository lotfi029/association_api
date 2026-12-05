using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using Inventory.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Settings;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>D4 «إعدادات الإنتاج»: the default fund and warehouse (each optional), with their names.</summary>
internal sealed class GetProductionSettingsHandler(KitchenDbContext db, IFundDirectory funds, IWarehouseDirectory warehouses)
    : IQueryHandler<GetProductionSettingsQuery, ProductionSettings>
{
    public async Task<Result<ProductionSettings>> HandleAsync(GetProductionSettingsQuery query, CancellationToken ct = default)
    {
        ProductionSetting? settings = await db.ProductionSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == ProductionSetting.SingletonId, ct);
        return await ProductionSettingsRead.ToContractAsync(settings?.DefaultFundId, settings?.DefaultWarehouseId, funds, warehouses, ct);
    }
}

/// <summary>D4: sets both defaults (null clears one). A fund must be active; a warehouse active and not the kitchen store.</summary>
internal sealed class UpdateProductionSettingsHandler(KitchenDbContext db, IFundDirectory funds, IWarehouseDirectory warehouses)
    : ICommandHandler<UpdateProductionSettingsCommand, ProductionSettings>
{
    public async Task<Result<ProductionSettings>> HandleAsync(UpdateProductionSettingsCommand command, CancellationToken ct = default)
    {
        Result sources = await LineSources.CheckAsync(funds, warehouses, command.DefaultFundId, command.DefaultWarehouseId, ct);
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

        settings.Set(command.DefaultFundId, command.DefaultWarehouseId);
        await db.SaveChangesAsync(ct);
        return await ProductionSettingsRead.ToContractAsync(settings.DefaultFundId, settings.DefaultWarehouseId, funds, warehouses, ct);
    }
}

internal static class ProductionSettingsRead
{
    public static async Task<ProductionSettings> ToContractAsync(
        Guid? fundId, Guid? warehouseId, IFundDirectory funds, IWarehouseDirectory warehouses, CancellationToken ct)
    {
        string? fundName = fundId is { } f ? (await funds.GetAsync([f], ct)).FirstOrDefault(x => x.Id == f)?.NameAr : null;
        string? warehouseName = warehouseId is { } w ? (await warehouses.GetAllAsync("All", ct)).FirstOrDefault(x => x.Id == w)?.NameAr : null;
        return new ProductionSettings(fundId, fundName, warehouseId, warehouseName);
    }
}
