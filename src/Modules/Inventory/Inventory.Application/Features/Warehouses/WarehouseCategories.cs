using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Application.Features.Ordering;
using Inventory.Contracts.Warehouses;
using Inventory.Domain.Errors;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

/// <summary>D12: the warehouse categories - list, create, edit, reorder (<c>ReorderLookup</c>), activate / deactivate. Never
/// deleted. Every write takes <see cref="LookupOrder.WarehouseCategoriesKey"/> first, so the name and order checks serialise.</summary>
internal static class WarehouseCategoryNames
{
    public static async Task<bool> TakenAsync(InventoryDbContext db, string name, Guid? exceptId, CancellationToken ct)
    {
        string wanted = UnitNames.Normalize(name);
        List<string> names = await db.WarehouseCategories.Where(c => exceptId == null || c.Id != exceptId).Select(c => c.NameAr).ToListAsync(ct);
        return names.Any(n => UnitNames.Normalize(n) == wanted);
    }
}

internal sealed class GetWarehouseCategoriesHandler(InventoryDbContext db)
    : IQueryHandler<GetWarehouseCategoriesQuery, IReadOnlyList<WarehouseCategorySummary>>
{
    public async Task<Result<IReadOnlyList<WarehouseCategorySummary>>> HandleAsync(GetWarehouseCategoriesQuery query, CancellationToken ct = default)
    {
        var rows = await db.WarehouseCategories
            .Where(c => query.IncludeInactive || c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new
            {
                c.Id,
                c.Code,
                c.NameAr,
                c.OutsideMainStock,
                c.Notes,
                c.SortOrder,
                c.IsActive,
                Count = db.Warehouses.Count(w => w.CategoryId == c.Id && !w.IsKitchenStore),
            })
            .ToListAsync(ct);
        return rows.Select(r => new WarehouseCategorySummary(
            r.Id, r.Code, r.NameAr, r.OutsideMainStock, r.Notes, r.SortOrder, r.IsActive, r.Code == WarehouseCategory.GeneralCode, r.Count)).ToList();
    }
}

internal sealed class CreateWarehouseCategoryValidator : AbstractValidator<CreateWarehouseCategoryCommand>
{
    public CreateWarehouseCategoryValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اكتب اسم الفئة.").MaximumLength(150);
        RuleFor(c => c.Notes).MaximumLength(500);
        RuleFor(c => c.SortOrder).InclusiveBetween(1, 100_000).When(c => c.SortOrder is not null);
    }
}

internal sealed class CreateWarehouseCategoryHandler(InventoryDbContext db) : ICommandHandler<CreateWarehouseCategoryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateWarehouseCategoryCommand command, CancellationToken ct = default)
    {
        await LookupOrder.LockAsync(db, LookupOrder.WarehouseCategoriesKey, ct);
        if (await WarehouseCategoryNames.TakenAsync(db, command.NameAr, null, ct))
        {
            return WarehouseErrors.CategoryNameTaken;
        }

        int sortOrder;
        if (command.SortOrder is { } requested)
        {
            if (await db.WarehouseCategories.Where(c => c.SortOrder == requested).Select(c => c.NameAr).FirstOrDefaultAsync(ct) is { } holder)
            {
                return LookupErrors.SortOrderTaken(requested, holder);
            }

            sortOrder = requested;
        }
        else
        {
            sortOrder = await LookupOrder.NextAsync(db.WarehouseCategories.Select(c => c.SortOrder), ct);
        }

        Result<WarehouseCategory> created = WarehouseCategory.Create(
            await LookupCodes.WarehouseCategoryAsync(db, ct), command.NameAr, command.OutsideMainStock, Blank(command.Notes)).AddTo(db.WarehouseCategories);
        if (created.IsFailure)
        {
            return created.Error;
        }

        Result set = created.Value!.SetSortOrder(sortOrder);
        if (set.IsFailure)
        {
            return set.Error;
        }

        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }

    internal static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

internal sealed class UpdateWarehouseCategoryValidator : AbstractValidator<UpdateWarehouseCategoryCommand>
{
    public UpdateWarehouseCategoryValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اكتب اسم الفئة.").MaximumLength(150);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class UpdateWarehouseCategoryHandler(InventoryDbContext db) : ICommandHandler<UpdateWarehouseCategoryCommand>
{
    public async Task<Result> HandleAsync(UpdateWarehouseCategoryCommand command, CancellationToken ct = default)
    {
        await LookupOrder.LockAsync(db, LookupOrder.WarehouseCategoriesKey, ct);
        WarehouseCategory? category = await db.WarehouseCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return WarehouseErrors.CategoryNotFound;
        }

        if (await WarehouseCategoryNames.TakenAsync(db, command.NameAr, category.Id, ct))
        {
            return WarehouseErrors.CategoryNameTaken;
        }

        Result updated = category.Update(command.NameAr, command.OutsideMainStock, CreateWarehouseCategoryHandler.Blank(command.Notes));
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetWarehouseCategoryActiveHandler(InventoryDbContext db) : ICommandHandler<SetWarehouseCategoryActiveCommand>
{
    public async Task<Result> HandleAsync(SetWarehouseCategoryActiveCommand command, CancellationToken ct = default)
    {
        await LookupOrder.LockAsync(db, LookupOrder.WarehouseCategoriesKey, ct);
        WarehouseCategory? category = await db.WarehouseCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return WarehouseErrors.CategoryNotFound;
        }

        if (command.IsActive)
        {
            category.Activate();
        }
        else if (category.IsGeneral)
        {
            return WarehouseErrors.CategoryGeneralLocked;
        }
        else
        {
            // A warehouse that already has the category keeps it (D12); only new picks are refused.
            category.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
