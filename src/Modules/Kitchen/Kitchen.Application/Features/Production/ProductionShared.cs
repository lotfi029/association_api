using BuildingBlocks;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Masters;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Production;

/// <summary>KV2-K6: the rules shared by the request / line handlers.</summary>
internal static class ProductionRules
{
    public const int MaxServings = 1_000_000;

    /// <summary>Loads a line for a write (404).</summary>
    public static async Task<Result<ProductionLine>> LineForWriteAsync(KitchenDbContext db, Guid id, CancellationToken ct)
    {
        ProductionLine? line = await db.ProductionLines.FirstOrDefaultAsync(l => l.Id == id, ct);
        return line is null ? LineErrors.NotFound : line;
    }

    /// <summary>The recipe version a line uses: the given one (of the meal), else the meal's current version.</summary>
    public static async Task<Result<Guid>> RecipeAsync(KitchenDbContext db, Guid mealId, Guid? versionId, CancellationToken ct)
    {
        if (versionId is { } v)
        {
            return await db.RecipeVersions.AnyAsync(r => r.Id == v && r.MealId == mealId, ct) ? v : RecipeErrors.NotFound;
        }

        Guid? current = await db.RecipeVersions.Where(r => r.MealId == mealId && r.IsActive).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
        return current is { } c ? c : LineErrors.NoRecipe;
    }

    /// <summary>D3: stages one Draft line (meal active, recipe, sponsor, fund, warehouse).</summary>
    public static async Task<Result<ProductionLine>> NewLineAsync(
        KitchenDbContext db, ISupplierDirectory suppliers, CreateProductionLineCommand input, Guid? fundId, Guid? warehouseId, CancellationToken ct)
    {
        Result<Meal> meal = await PlanningRules.ActiveMealAsync(db, input.MealId, ct);
        if (meal.IsFailure)
        {
            return meal.Error;
        }

        Result<Guid> recipe = await RecipeAsync(db, input.MealId, input.RecipeVersionId, ct);
        if (recipe.IsFailure)
        {
            return recipe.Error;
        }

        if (await Sponsors.CheckAsync(suppliers, input.SponsorSupplierId, ct) is { IsFailure: true } sponsor)
        {
            return sponsor.Error;
        }

        string number = await DocumentNumbering.NextAsync(db, "kpo_number_seq", "KPO", 6, ct);
        Result<ProductionLine> line = ProductionLine.Create(
            number, input.MealId, input.SponsorSupplierId, recipe.Value, input.Servings, input.PlannedDate, fundId, warehouseId, input.NameAr);
        if (line.IsSuccess && line.Value!.SetNotes(input.Notes) is { IsFailure: true } notes)
        {
            return notes.Error;
        }

        if (line.IsSuccess)
        {
            db.ProductionLines.Add(line.Value!);
        }

        return line;
    }

    public static Guid? Employee(ICurrentUser user) => Guid.TryParse(user.UserId, out Guid id) ? id : null;
}

/// <summary>D3 / KL-A6: a line's fund must exist and be active; its warehouse must be active and on «مخازن المطبخ». A null side
/// is allowed (a Draft may leave it empty).</summary>
internal static class LineSources
{
    public static async Task<Result> CheckAsync(
        KitchenDbContext db, Finance.Contracts.Funds.IFundDirectory funds, Inventory.Contracts.IWarehouseDirectory warehouses, Guid? fundId,
        Guid? warehouseId, CancellationToken ct)
    {
        if (warehouseId is not null)
        {
            await Kitchen.Infrastructure.Access.KitchenWarehouseListLock.AcquireAsync(db, ct);
        }

        if (warehouseId is { } listed && !await db.KitchenWarehouses.AnyAsync(k => k.WarehouseId == listed, ct))
        {
            return KitchenWarehouseErrors.NotOnList;
        }

        if (fundId is { } f && !(await funds.GetAsync([f], ct)).Any(x => x.Id == f && x.IsActive))
        {
            return LineErrors.FundInvalid;
        }

        if (warehouseId is { } w && !(await warehouses.GetAllAsync("All", ct)).Any(x => x.Id == w && x.IsActive))
        {
            return LineErrors.WarehouseInvalid;
        }

        return Result.Success();
    }
}

/// <summary>KV2-K6: the line rows of the reads (meal and recipe names in a fixed number of queries).</summary>
internal static class ProductionReads
{
    /// <summary>Fills the fund and warehouse names of the given rows (two reads whatever the row count).</summary>
    public static async Task<List<ProductionLineSummary>> NamedAsync(
        IReadOnlyList<ProductionLineSummary> rows, Finance.Contracts.Funds.IFundDirectory funds, Inventory.Contracts.IWarehouseDirectory warehouses, CancellationToken ct)
    {
        List<Guid> fundIds = [.. rows.Where(r => r.FundId is not null).Select(r => r.FundId!.Value).Distinct()];
        Dictionary<Guid, string> fundNames = fundIds.Count == 0 ? [] : (await funds.GetAsync(fundIds, ct)).ToDictionary(f => f.Id, f => f.NameAr);
        Dictionary<Guid, string> warehouseNames = rows.Any(r => r.WarehouseId is not null)
            ? (await warehouses.GetAllAsync("All", ct)).ToDictionary(w => w.Id, w => w.NameAr)
            : [];
        return [.. rows.Select(r => r with
        {
            FundNameAr = r.FundId is { } f ? fundNames.GetValueOrDefault(f) : null,
            WarehouseNameAr = r.WarehouseId is { } w ? warehouseNames.GetValueOrDefault(w) : null,
        })];
    }

    /// <summary>OP-120: the rows that say who created a line - its first status change, from nothing. The line itself stores no
    /// creator. The rows' <c>CreatedByEmployeeId</c> and the list's <c>createdByMe</c> filter both read this.</summary>
    public static IQueryable<ProductionLineStatusHistory> FirstStatusRows(KitchenDbContext db) =>
        db.ProductionLineStatusHistory.Where(h => h.FromStatus == null);

    public static async Task<List<ProductionLineSummary>> LinesAsync(
        KitchenDbContext db, IQueryable<ProductionLine> lines, CancellationToken ct)
    {
        List<ProductionLine> rows = await lines.AsNoTracking().OrderBy(l => l.PlannedDate).ThenBy(l => l.Number).ToListAsync(ct);
        List<Guid> meals = [.. rows.Select(l => l.MealId).Distinct()];
        List<Guid> versions = [.. rows.Select(l => l.RecipeVersionId).Distinct()];
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking().Where(m => meals.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        Dictionary<Guid, string> codes = await db.RecipeVersions.AsNoTracking().Where(v => versions.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Code, ct);
        List<Guid> ids = [.. rows.Select(l => l.Id)];
        var creators = (await FirstStatusRows(db).Where(h => ids.Contains(h.LineId))
                .OrderBy(h => h.AtUtc).ThenBy(h => h.Id).Select(h => new { h.LineId, h.EmployeeId }).ToListAsync(ct))
            .GroupBy(h => h.LineId).ToDictionary(g => g.Key, g => g.First().EmployeeId);
        return [.. rows.Select(l => new ProductionLineSummary(
            l.Id, l.Number, l.MealId, mealNames.GetValueOrDefault(l.MealId), l.SponsorSupplierId, l.RecipeVersionId, codes.GetValueOrDefault(l.RecipeVersionId),
            l.PlannedServings, l.ProducedServings, l.OpenServings, l.PlannedDate, LineStatusView.Display(l.Status).ToString(), l.ClosedReason, l.EstCost, l.EstPerServing, l.EstReadyDate,
            l.ApprovedAtUtc, l.RunCount, l.NameAr, l.Status.ToString(),
            LineStatusView.IsShort(l.Status, l.ProducedServings, l.PlannedServings), l.FundId, null, l.WarehouseId, null, creators.GetValueOrDefault(l.Id), l.Notes))];
    }
}
