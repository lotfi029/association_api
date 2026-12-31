using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Application.Features.Home;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Settings;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>D4 «إعدادات الإنتاج»: the default warehouse (optional) with its name. KL-A6: it is the default row of
/// «مخازن المطبخ». With it the numbers of the pages and the notifications (association_docs#300, #301). The settings row's own fund and warehouse columns are kept, unused (BR-007).</summary>
internal sealed class GetProductionSettingsHandler(KitchenDbContext db, IWarehouseDirectory warehouses)
    : IQueryHandler<GetProductionSettingsQuery, ProductionSettings>
{
    public async Task<Result<ProductionSettings>> HandleAsync(GetProductionSettingsQuery query, CancellationToken ct = default) =>
        await ProductionSettingsRead.CurrentAsync(db, warehouses, ct);
}

internal sealed class UpdateProductionSettingsValidator : AbstractValidator<UpdateProductionSettingsCommand>
{
    public UpdateProductionSettingsValidator()
    {
        RuleFor(c => c.MealsExpiringHours).InclusiveBetween(1, 168).WithMessage("عدد الساعات من 1 إلى 168.");
        RuleFor(c => c.DraftOrderDays).InclusiveBetween(1, 365).WithMessage("عدد الأيام من 1 إلى 365.");
        RuleFor(c => c.LineShortDays).InclusiveBetween(1, 365).WithMessage("عدد الأيام من 1 إلى 365.");
        RuleFor(c => c.LineFinishDays).InclusiveBetween(1, 365).WithMessage("عدد الأيام من 1 إلى 365.");
    }
}

/// <summary>KL-A6: a given warehouse must be on «مخازن المطبخ» and becomes its default; a null one leaves the default as it is, and a null
/// number its own.</summary>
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

        if (command.MealsExpiringHours is not null || command.DraftOrderDays is not null || command.LineShortDays is not null || command.LineFinishDays is not null)
        {
            Result numbers = await SetNumbersAsync(command, ct);
            if (numbers.IsFailure)
            {
                return numbers.Error;
            }
        }

        await db.SaveChangesAsync(ct);
        return await ProductionSettingsRead.CurrentAsync(db, warehouses, ct);
    }

    private async Task<Result> SetNumbersAsync(UpdateProductionSettingsCommand command, CancellationToken ct)
    {
        ProductionSetting? row = await db.ProductionSettings.FirstOrDefaultAsync(s => s.Id == ProductionSetting.SingletonId, ct);
        if (row is null)
        {
            row = ProductionSetting.New();
            db.ProductionSettings.Add(row);
        }

        Result[] set =
        [
            command.MealsExpiringHours is { } hours ? row.SetMealsExpiringHours(hours) : Result.Success(),
            command.DraftOrderDays is { } draft ? row.SetDraftOrderDays(draft) : Result.Success(),
            command.LineShortDays is { } shortOf ? row.SetLineShortDays(shortOf) : Result.Success(),
            command.LineFinishDays is { } finish ? row.SetLineFinishDays(finish) : Result.Success(),
        ];
        return set.FirstOrDefault(r => r.IsFailure) ?? Result.Success();
    }
}

internal static class ProductionSettingsRead
{
    public static async Task<ProductionSettings> CurrentAsync(KitchenDbContext db, IWarehouseDirectory warehouses, CancellationToken ct)
    {
        Guid? id = await db.KitchenWarehouses.AsNoTracking().Where(k => k.IsDefault).Select(k => (Guid?)k.WarehouseId).FirstOrDefaultAsync(ct);
        string? name = id is { } w ? (await warehouses.GetAllAsync("All", ct)).FirstOrDefault(x => x.Id == w)?.NameAr : null;
        KitchenNumbers numbers = await KitchenNumbers.ReadAsync(db, ct);
        return new ProductionSettings(id, name, numbers.MealsExpiringHours, numbers.DraftOrderDays, numbers.LineShortDays, numbers.LineFinishDays);
    }
}
