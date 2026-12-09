using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Production;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts.Masters;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Masters;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Masters;

/// <summary>
/// KV2-K4 (BRD §4.3, RC-1…5): recipe versions of a meal. A version used by a production line is frozen (K6 freezes it on line
/// creation; this route freezes by hand); a frozen version never changes - editing means a new version (copy + change). At
/// most one version per meal is current (<c>IsActive</c>, a partial unique index); new lines take it. Ingredient quantities are
/// in any unit that converts to the item's stock unit (V3), stored with that factor, so a requirement is qty × factor.
/// </summary>
internal static class RecipeReads
{
    public static async Task<List<RecipeVersionSummary>> SummariesAsync(KitchenDbContext db, IQueryable<RecipeVersion> versions, CancellationToken ct)
    {
        var rows = await versions
            .Select(v => new { v, Count = db.RecipeVersionIngredients.Count(i => i.VersionId == v.Id) })
            .OrderBy(x => x.v.Version)
            .ToListAsync(ct);
        return [.. rows.Select(x => Summary(x.v, x.Count))];
    }

    public static RecipeVersionSummary Summary(RecipeVersion v, int count) =>
        new(v.Id, v.Code, v.NameAr, v.Version, v.Mode.ToString(), v.YieldServings, v.IsActive, v.IsFrozen, v.FrozenAtUtc, count);

    public static async Task<Result<RecipeVersion>> EditableAsync(KitchenDbContext db, Guid versionId, CancellationToken ct)
    {
        // KV2-RV (26): the row is held while it is edited - an approve that freezes it (also FOR UPDATE) waits, so a recipe is never
        // changed after a line copied it.
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM kit.\"RecipeVersions\" WHERE \"Id\" = {versionId} FOR UPDATE").ToListAsync(ct);
        RecipeVersion? version = await db.RecipeVersions.FirstOrDefaultAsync(v => v.Id == versionId, ct);
        if (version is null)
        {
            return RecipeErrors.NotFound;
        }

        return version.IsFrozen ? RecipeErrors.Frozen : version;
    }

    /// <summary>The item is a V3 item or template, active, and the unit converts to its stock unit; returns the factor.</summary>
    public static async Task<Result<(Guid UomId, decimal Factor)>> UnitAsync(IKitchenStockPosting stock, Guid itemId, Guid? uomId, CancellationToken ct)
    {
        KitchenItemRef? item = (await stock.GetItemsAsync([itemId], ct)).FirstOrDefault();
        if (item is null)
        {
            return MasterErrors.ItemNotFound;
        }

        if (!item.IsActive)
        {
            return MasterErrors.ItemInactive;
        }

        Guid unit = uomId ?? item.StockUomId;
        decimal? factor = unit == item.StockUomId ? 1m : await stock.GetConversionFactorAsync(itemId, unit, ct);
        return factor is { } f ? (unit, f) : MasterErrors.UnitNotConvertible;
    }
}

internal sealed class GetRecipeVersionHandler(
    KitchenDbContext db, IKitchenStockPosting stock, IUnitCostEstimator estimator, ICurrentUser currentUser)
    : IQueryHandler<GetRecipeVersionQuery, RecipeVersionDetail>
{
    public async Task<Result<RecipeVersionDetail>> HandleAsync(GetRecipeVersionQuery query, CancellationToken ct = default)
    {
        RecipeVersion? version = await db.RecipeVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == query.Id, ct);
        if (version is null)
        {
            return RecipeErrors.NotFound;
        }

        string mealName = await db.Meals.Where(m => m.Id == version.MealId).Select(m => m.NameAr).FirstAsync(ct);
        List<RecipeVersionIngredient> ingredients = await db.RecipeVersionIngredients.AsNoTracking()
            .Where(i => i.VersionId == version.Id).OrderBy(i => i.CreatedAtUtc).ThenBy(i => i.Id).ToListAsync(ct);
        List<Guid> itemIds = [.. ingredients.Select(i => i.ItemId).Distinct()];
        var items = (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(i => i.ItemId);

        // MCS: the cost of one meal, priced like a new line in the default kitchen warehouse (LineMaterialsPlanner.PricesAsync).
        bool money = CostVisibility.Visible(currentUser);
        Dictionary<Guid, (decimal? Price, string Source)> prices = itemIds.Count == 0
            ? []
            : await LineMaterialsPlanner.PricesAsync(stock, estimator, await KitchenWarehouseList.DefaultAsync(db, ct) ?? Guid.Empty, itemIds, ct);
        decimal? perMeal = null;
        int unpriced = 0;
        List<RecipeIngredientItem> rows = [];
        foreach (RecipeVersionIngredient i in ingredients)
        {
            KitchenItemRef? item = items.GetValueOrDefault(i.ItemId);
            decimal perServing = version.PerServing(i.StockQty);
            (decimal? price, string source) = prices.GetValueOrDefault(i.ItemId, (null, PriceSources.None));
            decimal? cost = price is { } p ? perServing * p : null;
            if (cost is { } c)
            {
                perMeal = (perMeal ?? 0) + c;
            }
            else
            {
                unpriced++;
            }

            rows.Add(new RecipeIngredientItem(
                i.Id, i.ItemId, item?.Code, item?.NameAr, item?.IsTemplate ?? false, i.UomId, i.Qty, i.ConversionFactor, i.StockQty,
                decimal.Round(perServing, 6), i.Notes,
                money ? price : null, source, money && cost is { } x ? decimal.Round(x, 4) : null));
        }

        return new RecipeVersionDetail(
            RecipeReads.Summary(version, ingredients.Count), version.MealId, mealName, rows,
            money && perMeal is { } m ? decimal.Round(m, 2) : null,
            money && perMeal is { } b ? decimal.Round(b * version.YieldServings, 2) : null,
            unpriced);
    }
}

internal sealed class CreateRecipeVersionValidator : AbstractValidator<CreateRecipeVersionCommand>
{
    public CreateRecipeVersionValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الوصفة مطلوب.").MaximumLength(150);
        RuleFor(c => c.Mode).Must(m => EnumInput.TryParseDefined(m, out RecipeMode _)).WithMessage("نوع الوصفة غير صالح.");
        RuleFor(c => c.YieldServings).InclusiveBetween(1, 100000);
    }
}

internal sealed class CreateRecipeVersionHandler(KitchenDbContext db) : ICommandHandler<CreateRecipeVersionCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateRecipeVersionCommand command, CancellationToken ct = default)
    {
        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == command.MealId, ct);
        if (meal is null)
        {
            return MealErrors.NotFound;
        }

        // Serialise version numbers per meal (two concurrent creates would otherwise pick the same next number).
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM kit.\"Meals\" WHERE \"Id\" = {meal.Id} FOR UPDATE", ct);
        int next = (await db.RecipeVersions.Where(v => v.MealId == meal.Id).MaxAsync(v => (int?)v.Version, ct) ?? 0) + 1;
        EnumInput.TryParseDefined(command.Mode, out RecipeMode mode);
        string code = await DocumentNumbering.NextAsync(db, "rcp_number_seq", "RCP", 4, ct);
        Result<RecipeVersion> created = RecipeVersion.Create(meal.Id, code, command.NameAr, next, mode, command.YieldServings);
        if (created.IsFailure)
        {
            return created.Error;
        }

        RecipeVersion version = created.Value!;
        db.RecipeVersions.Add(version);
        if (command.CopyFromVersionId is { } from)
        {
            RecipeVersion? source = await db.RecipeVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == from && v.MealId == meal.Id, ct);
            if (source is null)
            {
                return RecipeErrors.NotFound;
            }

            // A copy across modes rescales nothing: the quantities keep their meaning only when the mode and yield match, so
            // the copy is exact for the same mode/yield and the cook adjusts otherwise (shown per serving on the version).
            List<RecipeVersionIngredient> copy = await db.RecipeVersionIngredients.AsNoTracking().Where(i => i.VersionId == source.Id).ToListAsync(ct);
            foreach (RecipeVersionIngredient i in copy)
            {
                Result<RecipeVersionIngredient> row = RecipeVersionIngredient.Create(version.Id, i.ItemId, i.UomId, i.ConversionFactor, i.Qty, i.Notes);
                if (row.IsFailure)
                {
                    return row.Error;
                }

                db.RecipeVersionIngredients.Add(row.Value!);
            }
        }

        await db.SaveChangesAsync(ct);
        return version.Id;
    }
}

internal sealed class UpdateRecipeVersionValidator : AbstractValidator<UpdateRecipeVersionCommand>
{
    public UpdateRecipeVersionValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الوصفة مطلوب.").MaximumLength(150);
        RuleFor(c => c.Mode).Must(m => EnumInput.TryParseDefined(m, out RecipeMode _)).WithMessage("نوع الوصفة غير صالح.");
        RuleFor(c => c.YieldServings).InclusiveBetween(1, 100000);
    }
}

internal sealed class UpdateRecipeVersionHandler(KitchenDbContext db) : ICommandHandler<UpdateRecipeVersionCommand>
{
    public async Task<Result> HandleAsync(UpdateRecipeVersionCommand command, CancellationToken ct = default)
    {
        Result<RecipeVersion> version = await RecipeReads.EditableAsync(db, command.Id, ct);
        if (version.IsFailure)
        {
            return version.Error;
        }

        EnumInput.TryParseDefined(command.Mode, out RecipeMode mode);
        Result updated = version.Value!.Update(command.NameAr, mode, command.YieldServings);
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class AddRecipeIngredientValidator : AbstractValidator<AddRecipeIngredientCommand>
{
    public AddRecipeIngredientValidator()
    {
        RuleFor(c => c.ItemId).NotEmpty();
        RuleFor(c => c.Qty).GreaterThan(0).WithMessage("كمية المكوّن يجب أن تكون أكبر من صفر.").LessThanOrEqualTo(1_000_000).PrecisionScale(18, 6, true);
        RuleFor(c => c.Notes).MaximumLength(300);
    }
}

internal sealed class AddRecipeIngredientHandler(KitchenDbContext db, IKitchenStockPosting stock) : ICommandHandler<AddRecipeIngredientCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddRecipeIngredientCommand command, CancellationToken ct = default)
    {
        Result<RecipeVersion> version = await RecipeReads.EditableAsync(db, command.VersionId, ct);
        if (version.IsFailure)
        {
            return version.Error;
        }

        if (await db.RecipeVersionIngredients.AnyAsync(i => i.VersionId == command.VersionId && i.ItemId == command.ItemId, ct))
        {
            return RecipeErrors.DuplicateIngredient;
        }

        Result<(Guid UomId, decimal Factor)> unit = await RecipeReads.UnitAsync(stock, command.ItemId, command.UomId, ct);
        if (unit.IsFailure)
        {
            return unit.Error;
        }

        Result<RecipeVersionIngredient> created = RecipeVersionIngredient.Create(
            command.VersionId, command.ItemId, unit.Value.UomId, unit.Value.Factor, command.Qty, command.Notes);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.RecipeVersionIngredients.Add(created.Value!);
        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class UpdateRecipeIngredientValidator : AbstractValidator<UpdateRecipeIngredientCommand>
{
    public UpdateRecipeIngredientValidator()
    {
        RuleFor(c => c.Qty).GreaterThan(0).WithMessage("كمية المكوّن يجب أن تكون أكبر من صفر.").LessThanOrEqualTo(1_000_000).PrecisionScale(18, 6, true);
        RuleFor(c => c.Notes).MaximumLength(300);
    }
}

internal sealed class UpdateRecipeIngredientHandler(KitchenDbContext db, IKitchenStockPosting stock) : ICommandHandler<UpdateRecipeIngredientCommand>
{
    public async Task<Result> HandleAsync(UpdateRecipeIngredientCommand command, CancellationToken ct = default)
    {
        Result<RecipeVersion> version = await RecipeReads.EditableAsync(db, command.VersionId, ct);
        if (version.IsFailure)
        {
            return version.Error;
        }

        RecipeVersionIngredient? ingredient = await db.RecipeVersionIngredients.FirstOrDefaultAsync(i => i.Id == command.IngredientId && i.VersionId == command.VersionId, ct);
        if (ingredient is null)
        {
            return MasterErrors.IngredientNotFound;
        }

        Result<(Guid UomId, decimal Factor)> unit = await RecipeReads.UnitAsync(stock, ingredient.ItemId, command.UomId, ct);
        if (unit.IsFailure)
        {
            return unit.Error;
        }

        Result updated = ingredient.Update(unit.Value.UomId, unit.Value.Factor, command.Qty, command.Notes);
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Removing an ingredient of a NOT frozen version is an edit of a draft recipe (nothing used it) - the KV2 recorded
/// exception for draft configuration rows (CLAUDE.md `## KV2`).</summary>
internal sealed class RemoveRecipeIngredientHandler(KitchenDbContext db) : ICommandHandler<RemoveRecipeIngredientCommand>
{
    public async Task<Result> HandleAsync(RemoveRecipeIngredientCommand command, CancellationToken ct = default)
    {
        Result<RecipeVersion> version = await RecipeReads.EditableAsync(db, command.VersionId, ct);
        if (version.IsFailure)
        {
            return version.Error;
        }

        RecipeVersionIngredient? ingredient = await db.RecipeVersionIngredients.FirstOrDefaultAsync(i => i.Id == command.IngredientId && i.VersionId == command.VersionId, ct);
        if (ingredient is null)
        {
            return MasterErrors.IngredientNotFound;
        }

        db.RecipeVersionIngredients.Remove(ingredient);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ActivateRecipeVersionHandler(KitchenDbContext db) : ICommandHandler<ActivateRecipeVersionCommand>
{
    public async Task<Result> HandleAsync(ActivateRecipeVersionCommand command, CancellationToken ct = default)
    {
        RecipeVersion? version = await db.RecipeVersions.FirstOrDefaultAsync(v => v.Id == command.Id, ct);
        if (version is null)
        {
            return RecipeErrors.NotFound;
        }

        if (!await db.RecipeVersionIngredients.AnyAsync(i => i.VersionId == version.Id, ct))
        {
            return RecipeErrors.NoIngredients;
        }

        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM kit.\"Meals\" WHERE \"Id\" = {version.MealId} FOR UPDATE", ct);
        List<RecipeVersion> current = await db.RecipeVersions.Where(v => v.MealId == version.MealId && v.IsActive && v.Id != version.Id).ToListAsync(ct);
        foreach (RecipeVersion other in current)
        {
            other.SetCurrent(false);
        }

        // Two saves: the partial unique index (one current per meal) is checked per statement.
        await db.SaveChangesAsync(ct);
        version.SetCurrent(true);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class FreezeRecipeVersionHandler(KitchenDbContext db, TimeProvider time) : ICommandHandler<FreezeRecipeVersionCommand>
{
    public async Task<Result> HandleAsync(FreezeRecipeVersionCommand command, CancellationToken ct = default)
    {
        RecipeVersion? version = await db.RecipeVersions.FirstOrDefaultAsync(v => v.Id == command.Id, ct);
        if (version is null)
        {
            return RecipeErrors.NotFound;
        }

        if (!await db.RecipeVersionIngredients.AnyAsync(i => i.VersionId == version.Id, ct))
        {
            return RecipeErrors.NoIngredients;
        }

        version.Freeze(time.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
