using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Masters;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Masters;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Masters;

/// <summary>KV2-K4 (BRD ME-2): the meal category lookup - org-wide master data (no kitchen scope), Kitchen.Meals.*.</summary>
internal sealed class GetMealCategoriesHandler(KitchenDbContext db) : IQueryHandler<GetMealCategoriesQuery, IReadOnlyList<MealCategoryItem>>
{
    public async Task<Result<IReadOnlyList<MealCategoryItem>>> HandleAsync(GetMealCategoriesQuery query, CancellationToken ct = default) =>
        await db.MealCategories.AsNoTracking()
            .Where(c => query.IncludeInactive || c.IsActive)
            .OrderBy(c => c.NameAr).ThenBy(c => c.Id)
            .Select(c => new MealCategoryItem(c.Id, c.NameAr, c.IsActive))
            .ToListAsync(ct);
}

internal sealed class CreateMealCategoryValidator : AbstractValidator<CreateMealCategoryCommand>
{
    public CreateMealCategoryValidator() => RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم التصنيف مطلوب.").MaximumLength(150);
}

internal sealed class CreateMealCategoryHandler(KitchenDbContext db) : ICommandHandler<CreateMealCategoryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMealCategoryCommand command, CancellationToken ct = default)
    {
        string name = command.NameAr.Trim();
        if (await db.MealCategories.AnyAsync(c => c.NameAr == name, ct))
        {
            return MasterErrors.NameTaken;
        }

        Result<MealCategory> created = MealCategory.Create(name);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.MealCategories.Add(created.Value!);
        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class UpdateMealCategoryValidator : AbstractValidator<UpdateMealCategoryCommand>
{
    public UpdateMealCategoryValidator() => RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم التصنيف مطلوب.").MaximumLength(150);
}

internal sealed class UpdateMealCategoryHandler(KitchenDbContext db) : ICommandHandler<UpdateMealCategoryCommand>
{
    public async Task<Result> HandleAsync(UpdateMealCategoryCommand command, CancellationToken ct = default)
    {
        MealCategory? category = await db.MealCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return MasterErrors.CategoryNotFound;
        }

        string name = command.NameAr.Trim();
        if (await db.MealCategories.AnyAsync(c => c.NameAr == name && c.Id != command.Id, ct))
        {
            return MasterErrors.NameTaken;
        }

        Result renamed = category.Rename(name);
        if (renamed.IsFailure)
        {
            return renamed;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetMealCategoryActiveHandler(KitchenDbContext db) : ICommandHandler<SetMealCategoryActiveCommand>
{
    public async Task<Result> HandleAsync(SetMealCategoryActiveCommand command, CancellationToken ct = default)
    {
        MealCategory? category = await db.MealCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return MasterErrors.CategoryNotFound;
        }

        category.SetActiveFlag(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
