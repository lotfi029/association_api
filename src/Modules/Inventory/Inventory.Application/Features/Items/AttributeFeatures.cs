using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Application.Features.Ordering;
using Inventory.Contracts.Items;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Items;

internal sealed class GetItemAttributesHandler(InventoryDbContext db) : IQueryHandler<GetItemAttributesQuery, IReadOnlyList<ItemAttributeSummary>>
{
    public async Task<Result<IReadOnlyList<ItemAttributeSummary>>> HandleAsync(GetItemAttributesQuery query, CancellationToken ct = default)
    {
        List<ItemAttribute> attributes = await db.ItemAttributes.AsNoTracking().Where(a => query.IncludeInactive || a.IsActive)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.NameAr).ThenBy(a => a.Id).ToListAsync(ct);
        List<Guid> ids = [.. attributes.Select(a => a.Id)];
        List<ItemAttributeValue> values = await db.ItemAttributeValues.AsNoTracking().Where(v => ids.Contains(v.AttributeId) && (query.IncludeInactive || v.IsActive))
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Code).ToListAsync(ct);
        List<Guid> unitIds = [.. values.Select(v => v.UomId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> unitNames = await db.UnitsOfMeasure.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NameAr, ct);
        return Result.Success<IReadOnlyList<ItemAttributeSummary>>([.. attributes.Select(a => new ItemAttributeSummary(
            a.Id, a.NameAr, a.IsActive,
            [.. values.Where(v => v.AttributeId == a.Id).Select(v => new ItemAttributeValueItem(
                v.Id, v.Value, v.Code, v.SortOrder, v.IsActive, v.UomId, v.UomId is { } u ? unitNames.GetValueOrDefault(u) : null))],
            a.Code, a.SortOrder, a.IsUnit))]);
    }
}

internal sealed class CreateItemAttributeValidator : AbstractValidator<CreateItemAttributeCommand>
{
    public CreateItemAttributeValidator() => RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم السمة مطلوب.").MaximumLength(100);
}

internal sealed class CreateItemAttributeHandler(InventoryDbContext db) : ICommandHandler<CreateItemAttributeCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateItemAttributeCommand command, CancellationToken ct = default)
    {
        string name = command.NameAr.Trim();
        if (await db.ItemAttributes.AnyAsync(a => a.NameAr == name, ct))
        {
            return Result.Failure<Guid>(ItemErrors.AttributeNameTaken);
        }

        await LookupOrder.LockAsync(db, LookupOrder.AttributesKey, ct);
        int sortOrder;
        if (command.SortOrder is { } requested)
        {
            if (await db.ItemAttributes.Where(a => a.SortOrder == requested).Select(a => a.NameAr).FirstOrDefaultAsync(ct) is { } holder)
            {
                return Result.Failure<Guid>(LookupErrors.SortOrderTaken(requested, holder));
            }

            sortOrder = requested;
        }
        else
        {
            sortOrder = await LookupOrder.NextAsync(db.ItemAttributes.Select(a => a.SortOrder), ct);
        }

        Result<ItemAttribute> created = ItemAttribute.Create(await LookupCodes.ItemAttributeAsync(db, ct), name, command.IsUnit).AddTo(db.ItemAttributes);
        if (created.IsFailure)
        {
            return Result.Failure<Guid>(created.Error);
        }

        created.Value!.SetSortOrder(sortOrder);
        await db.SaveChangesAsync(ct);
        return Result.Success(created.Value!.Id);
    }
}

internal sealed class UpdateItemAttributeValidator : AbstractValidator<UpdateItemAttributeCommand>
{
    public UpdateItemAttributeValidator() => RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم السمة مطلوب.").MaximumLength(100);
}

internal sealed class UpdateItemAttributeHandler(InventoryDbContext db) : ICommandHandler<UpdateItemAttributeCommand>
{
    public async Task<Result> HandleAsync(UpdateItemAttributeCommand command, CancellationToken ct = default)
    {
        ItemAttribute? attribute = await db.ItemAttributes.FirstOrDefaultAsync(a => a.Id == command.Id, ct);
        if (attribute is null)
        {
            return ItemErrors.AttributeNotFound;
        }

        string name = command.NameAr.Trim();
        if (await db.ItemAttributes.AnyAsync(a => a.Id != command.Id && a.NameAr == name, ct))
        {
            return ItemErrors.AttributeNameTaken;
        }

        Result renamed = attribute.Rename(name);
        if (renamed.IsFailure)
        {
            return renamed;
        }

        if (command.SortOrder is { } requested && requested != attribute.SortOrder)
        {
            await LookupOrder.LockAsync(db, LookupOrder.AttributesKey, ct);
            if (await db.ItemAttributes.Where(a => a.Id != attribute.Id && a.SortOrder == requested).Select(a => a.NameAr).FirstOrDefaultAsync(ct) is { } holder)
            {
                return LookupErrors.SortOrderTaken(requested, holder);
            }

            Result ordered = attribute.SetSortOrder(requested);
            if (ordered.IsFailure)
            {
                return ordered;
            }
        }

        // INV3-UA (U3): the kind changes only while the attribute has no values.
        if (command.IsUnit is { } isUnit && isUnit != attribute.IsUnit)
        {
            if (await db.ItemAttributeValues.AnyAsync(v => v.AttributeId == attribute.Id, ct))
            {
                return ItemErrors.AttributeKindLocked;
            }

            attribute.SetUnit(isUnit);
        }

        attribute.SetActiveFlag(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class AddAttributeValueValidator : AbstractValidator<AddAttributeValueCommand>
{
    public AddAttributeValueValidator()
    {
        RuleFor(c => c.Value).NotEmpty().WithMessage("القيمة مطلوبة.").MaximumLength(100);
        RuleFor(c => c.Code).NotEmpty().WithMessage("رمز القيمة مطلوب.").MaximumLength(20)
            .Matches("^[A-Za-z0-9]+$").WithMessage("رمز القيمة: حروف لاتينية وأرقام فقط.");
        RuleFor(c => c.SortOrder).InclusiveBetween(0, 10_000);
    }
}

internal sealed class AddAttributeValueHandler(InventoryDbContext db) : ICommandHandler<AddAttributeValueCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddAttributeValueCommand command, CancellationToken ct = default)
    {
        ItemAttribute? attribute = await db.ItemAttributes.AsNoTracking().FirstOrDefaultAsync(a => a.Id == command.AttributeId, ct);
        if (attribute is null)
        {
            return Result.Failure<Guid>(ItemErrors.AttributeNotFound);
        }

        if (await UnitValueRules.CheckAsync(db, attribute, command.UomId, null, ct) is { } unitError)
        {
            return Result.Failure<Guid>(unitError);
        }

        string value = command.Value.Trim(), code = command.Code.Trim().ToUpperInvariant();
        if (await db.ItemAttributeValues.AnyAsync(v => v.AttributeId == command.AttributeId && (v.Value == value || v.Code == code), ct))
        {
            return Result.Failure<Guid>(ItemErrors.AttributeValueDuplicate);
        }

        await LookupOrder.LockAsync(db, LookupOrder.AttributeValuesKey, ct);
        IQueryable<ItemAttributeValue> scope = db.ItemAttributeValues.Where(v => v.AttributeId == command.AttributeId);
        int sortOrder = command.SortOrder;
        if (sortOrder > 0)
        {
            if (await scope.Where(v => v.SortOrder == sortOrder).Select(v => v.Value).FirstOrDefaultAsync(ct) is { } holder)
            {
                return Result.Failure<Guid>(LookupErrors.SortOrderTaken(sortOrder, holder));
            }
        }
        else
        {
            sortOrder = await LookupOrder.NextAsync(scope.Select(v => v.SortOrder), ct);
        }

        Result<ItemAttributeValue> created = ItemAttributeValue.Create(command.AttributeId, value, code, sortOrder, command.UomId).AddTo(db.ItemAttributeValues);
        if (created.IsFailure)
        {
            return Result.Failure<Guid>(created.Error);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(created.Value!.Id);
    }
}

internal sealed class UpdateAttributeValueValidator : AbstractValidator<UpdateAttributeValueCommand>
{
    public UpdateAttributeValueValidator()
    {
        RuleFor(c => c.Value).NotEmpty().WithMessage("القيمة مطلوبة.").MaximumLength(100);
        RuleFor(c => c.Code).NotEmpty().WithMessage("رمز القيمة مطلوب.").MaximumLength(20)
            .Matches("^[A-Za-z0-9]+$").WithMessage("رمز القيمة: حروف لاتينية وأرقام فقط.");
        RuleFor(c => c.SortOrder).InclusiveBetween(0, 10_000);
    }
}

/// <summary>A value a variant uses can be renamed and deactivated, never deleted (its variants keep it). Its code is
/// fixed once a variant uses it - the variant codes were built from it - and so is its unit (INV3-UA U8: the variants are
/// stocked in it). A change of either locks the value row FOR UPDATE first (N5); CreateVariants reads it FOR SHARE.</summary>
internal sealed class UpdateAttributeValueHandler(InventoryDbContext db) : ICommandHandler<UpdateAttributeValueCommand>
{
    public async Task<Result> HandleAsync(UpdateAttributeValueCommand command, CancellationToken ct = default)
    {
        ItemAttributeValue? row = await db.ItemAttributeValues.FirstOrDefaultAsync(v => v.Id == command.ValueId && v.AttributeId == command.AttributeId, ct);
        if (row is null)
        {
            return ItemErrors.AttributeValueNotFound;
        }

        string value = command.Value.Trim(), code = command.Code.Trim().ToUpperInvariant();
        if (await db.ItemAttributeValues.AnyAsync(v => v.AttributeId == command.AttributeId && v.Id != command.ValueId && (v.Value == value || v.Code == code), ct))
        {
            return ItemErrors.AttributeValueDuplicate;
        }

        ItemAttribute attribute = await db.ItemAttributes.AsNoTracking().FirstAsync(a => a.Id == row.AttributeId, ct);
        if (await UnitValueRules.CheckAsync(db, attribute, command.UomId, row, ct) is { } unitError)
        {
            return unitError;
        }

        bool unitChanges = command.UomId != row.UomId;
        if (code != row.Code || unitChanges)
        {
            await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM inv."ItemAttributeValues" WHERE "Id" = {row.Id} FOR UPDATE""").ToListAsync(ct);
            if (await db.ItemVariantAttributes.AnyAsync(a => a.ValueId == row.Id, ct))
            {
                return code != row.Code ? ItemErrors.AttributeValueCodeLocked : ItemErrors.AttributeValueUomLocked;
            }
        }

        if (command.SortOrder > 0 && command.SortOrder != row.SortOrder)
        {
            await LookupOrder.LockAsync(db, LookupOrder.AttributeValuesKey, ct);
            if (await db.ItemAttributeValues.Where(v => v.AttributeId == row.AttributeId && v.Id != row.Id && v.SortOrder == command.SortOrder)
                    .Select(v => v.Value).FirstOrDefaultAsync(ct) is { } holder)
            {
                return LookupErrors.SortOrderTaken(command.SortOrder, holder);
            }
        }

        Result updated = row.Update(value, code, command.SortOrder);
        if (updated.IsFailure)
        {
            return updated;
        }

        if (unitChanges)
        {
            Result unit = row.SetUom(command.UomId);
            if (unit.IsFailure)
            {
                return unit;
            }
        }

        row.SetActiveFlag(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>INV3-UA (U2): a unit attribute's value names exactly one active unit, once per attribute; any other value
/// names none. <paramref name="current"/> is the value being edited (null on add); its unchanged unit is not re-checked
/// for being active (deactivating a unit later must not block renaming the value).</summary>
internal static class UnitValueRules
{
    public static async Task<Error?> CheckAsync(InventoryDbContext db, ItemAttribute attribute, Guid? uomId, ItemAttributeValue? current, CancellationToken ct)
    {
        if (!attribute.IsUnit)
        {
            return uomId is null ? null : ItemErrors.AttributeValueUomNotAllowed;
        }

        if (uomId is not { } unit)
        {
            return ItemErrors.AttributeValueUomRequired;
        }

        if (unit != current?.UomId && !await db.UnitsOfMeasure.AnyAsync(u => u.Id == unit && u.IsActive, ct))
        {
            return ItemErrors.UomNotFound;
        }

        Guid? self = current?.Id;
        return await db.ItemAttributeValues.AnyAsync(v => v.AttributeId == attribute.Id && v.UomId == unit && v.Id != self, ct)
            ? ItemErrors.AttributeValueUomDuplicate
            : null;
    }
}
