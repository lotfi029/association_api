using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Kitchen.Contracts.Masters;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Masters;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Masters;

/// <summary>KV2-K4 (BRD §4.2): meals - org-wide master data (no kitchen scope), <c>MEAL_</c> codes, no sponsor (D2).</summary>
internal static class MealReads
{
    public static async Task<List<MealSummary>> SummariesAsync(KitchenDbContext db, IQueryable<Meal> meals, CancellationToken ct)
    {
        var rows = await meals
            .GroupJoin(db.MealCategories, m => m.CategoryId, c => c.Id, (m, cs) => new { m, cs })
            .SelectMany(x => x.cs.DefaultIfEmpty(), (x, c) => new { x.m, CategoryNameAr = c == null ? null : c.NameAr })
            .OrderBy(x => x.m.Code).ThenBy(x => x.m.Id)
            .ToListAsync(ct);
        Guid[] ids = [.. rows.Select(r => r.m.Id)];
        var versions = await db.RecipeVersions.AsNoTracking().Where(v => ids.Contains(v.MealId))
            .Select(v => new { v.MealId, v.Id, v.Code, v.IsActive }).ToListAsync(ct);
        ILookup<Guid, (Guid Id, string Code, bool IsActive)> byMeal = versions.ToLookup(v => v.MealId, v => (v.Id, v.Code, v.IsActive));
        return [.. rows.Select(r =>
        {
            (Guid Id, string Code, bool IsActive)[] current = [.. byMeal[r.m.Id].Where(v => v.IsActive)];
            return new MealSummary(
                r.m.Id, r.m.Code, r.m.NameAr, r.m.CategoryId, r.CategoryNameAr, r.m.UnitLabel, r.m.ShelfLifeInUnit, r.m.ShelfLifeUnit.ToString(),
                r.m.ShelfLifeHours, r.m.Description, r.m.IsActive, current.Length > 0 ? current[0].Id : null, current.Length > 0 ? current[0].Code : null,
                byMeal[r.m.Id].Count());
        })];
    }

    public static Task<Result> CheckCategoryAsync(KitchenDbContext db, Guid? categoryId, Guid? currentCategoryId, CancellationToken ct) =>
        CheckAsync(db, categoryId, currentCategoryId, ct);

    private static async Task<Result> CheckAsync(KitchenDbContext db, Guid? categoryId, Guid? currentCategoryId, CancellationToken ct)
    {
        if (categoryId is not { } id)
        {
            return Result.Success();
        }

        var category = await db.MealCategories.AsNoTracking().Where(c => c.Id == id).Select(c => new { c.IsActive }).FirstOrDefaultAsync(ct);
        if (category is null)
        {
            return MasterErrors.CategoryNotFound;
        }

        // An inactive category the meal already has stays selectable on an edit; a new pick must be active.
        return category.IsActive || id == currentCategoryId ? Result.Success() : MasterErrors.CategoryInactive;
    }
}

internal sealed class GetMealsHandler(KitchenDbContext db) : IQueryHandler<GetMealsQuery, IReadOnlyList<MealSummary>>
{
    public async Task<Result<IReadOnlyList<MealSummary>>> HandleAsync(GetMealsQuery query, CancellationToken ct = default)
    {
        IQueryable<Meal> meals = db.Meals.AsNoTracking().Where(m => query.IncludeInactive || m.IsActive);
        if (query.CategoryId is { } category)
        {
            meals = meals.Where(m => m.CategoryId == category);
        }

        if (LikePattern.Contains(query.Search) is { } pattern)
        {
            meals = meals.Where(m => EF.Functions.ILike(m.NameAr, pattern, LikePattern.EscapeChar) || EF.Functions.ILike(m.Code, pattern, LikePattern.EscapeChar));
        }

        return await MealReads.SummariesAsync(db, meals, ct);
    }
}

internal sealed class GetMealHandler(KitchenDbContext db) : IQueryHandler<GetMealQuery, MealDetail>
{
    public async Task<Result<MealDetail>> HandleAsync(GetMealQuery query, CancellationToken ct = default)
    {
        List<MealSummary> found = await MealReads.SummariesAsync(db, db.Meals.AsNoTracking().Where(m => m.Id == query.Id), ct);
        if (found.Count == 0)
        {
            return MealErrors.NotFound;
        }

        List<RecipeVersionSummary> versions = await RecipeReads.SummariesAsync(db, db.RecipeVersions.AsNoTracking().Where(v => v.MealId == query.Id), ct);
        return new MealDetail(found[0], versions);
    }
}

internal sealed class CreateMealValidator : AbstractValidator<CreateMealCommand>
{
    public CreateMealValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الوجبة مطلوب.").MaximumLength(150);
        RuleFor(c => c.UnitLabel).MaximumLength(50);
        RuleFor(c => c.ShelfLife).GreaterThan(0).WithMessage("مدة الصلاحية يجب أن تكون أكبر من صفر.").LessThanOrEqualTo(8760);
        RuleFor(c => c.ShelfLifeUnit).Must(u => EnumInput.TryParseDefined(u, out ShelfLifeUnit _)).WithMessage("وحدة الصلاحية غير صالحة.");
        RuleFor(c => c.Description).MaximumLength(1000);
    }
}

internal sealed class CreateMealHandler(KitchenDbContext db) : ICommandHandler<CreateMealCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMealCommand command, CancellationToken ct = default)
    {
        Result category = await MealReads.CheckCategoryAsync(db, command.CategoryId, null, ct);
        if (category.IsFailure)
        {
            return category.Error;
        }

        EnumInput.TryParseDefined(command.ShelfLifeUnit, out ShelfLifeUnit unit);
        string code = await DocumentNumbering.NextAsync(db, "meal_code_seq", "MEAL", 4, ct);
        Result<Meal> created = Meal.Create(code, command.NameAr, command.CategoryId, command.UnitLabel, command.ShelfLife, unit, command.Description);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Meals.Add(created.Value!);
        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class UpdateMealValidator : AbstractValidator<UpdateMealCommand>
{
    public UpdateMealValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الوجبة مطلوب.").MaximumLength(150);
        RuleFor(c => c.UnitLabel).MaximumLength(50);
        RuleFor(c => c.ShelfLife).GreaterThan(0).WithMessage("مدة الصلاحية يجب أن تكون أكبر من صفر.").LessThanOrEqualTo(8760);
        RuleFor(c => c.ShelfLifeUnit).Must(u => EnumInput.TryParseDefined(u, out ShelfLifeUnit _)).WithMessage("وحدة الصلاحية غير صالحة.");
        RuleFor(c => c.Description).MaximumLength(1000);
    }
}

internal sealed class UpdateMealHandler(KitchenDbContext db) : ICommandHandler<UpdateMealCommand>
{
    public async Task<Result> HandleAsync(UpdateMealCommand command, CancellationToken ct = default)
    {
        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == command.Id, ct);
        if (meal is null)
        {
            return MealErrors.NotFound;
        }

        Result category = await MealReads.CheckCategoryAsync(db, command.CategoryId, meal.CategoryId, ct);
        if (category.IsFailure)
        {
            return category;
        }

        EnumInput.TryParseDefined(command.ShelfLifeUnit, out ShelfLifeUnit unit);
        Result updated = meal.Update(command.NameAr, command.CategoryId, command.UnitLabel, command.ShelfLife, unit, command.Description);
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetMealActiveHandler(KitchenDbContext db) : ICommandHandler<SetMealActiveCommand>
{
    public async Task<Result> HandleAsync(SetMealActiveCommand command, CancellationToken ct = default)
    {
        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == command.Id, ct);
        if (meal is null)
        {
            return MealErrors.NotFound;
        }

        if (command.IsActive)
        {
            meal.Activate();
        }
        else
        {
            meal.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
