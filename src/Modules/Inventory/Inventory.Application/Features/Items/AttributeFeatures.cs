using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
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
            .OrderBy(a => a.NameAr).ThenBy(a => a.Id).ToListAsync(ct);
        List<Guid> ids = [.. attributes.Select(a => a.Id)];
        List<ItemAttributeValue> values = await db.ItemAttributeValues.AsNoTracking().Where(v => ids.Contains(v.AttributeId) && (query.IncludeInactive || v.IsActive))
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Code).ToListAsync(ct);
        return Result.Success<IReadOnlyList<ItemAttributeSummary>>([.. attributes.Select(a => new ItemAttributeSummary(
            a.Id, a.NameAr, a.IsActive,
            [.. values.Where(v => v.AttributeId == a.Id).Select(v => new ItemAttributeValueItem(v.Id, v.Value, v.Code, v.SortOrder, v.IsActive))], a.Code))]);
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

        Result<ItemAttribute> created = ItemAttribute.Create(await LookupCodes.ItemAttributeAsync(db, ct), name).AddTo(db.ItemAttributes);
        if (created.IsFailure)
        {
            return Result.Failure<Guid>(created.Error);
        }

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
        if (!await db.ItemAttributes.AnyAsync(a => a.Id == command.AttributeId, ct))
        {
            return Result.Failure<Guid>(ItemErrors.AttributeNotFound);
        }

        string value = command.Value.Trim(), code = command.Code.Trim().ToUpperInvariant();
        if (await db.ItemAttributeValues.AnyAsync(v => v.AttributeId == command.AttributeId && (v.Value == value || v.Code == code), ct))
        {
            return Result.Failure<Guid>(ItemErrors.AttributeValueDuplicate);
        }

        Result<ItemAttributeValue> created = ItemAttributeValue.Create(command.AttributeId, value, code, command.SortOrder).AddTo(db.ItemAttributeValues);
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
/// fixed once a variant uses it - the variant codes were built from it.</summary>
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

        if (code != row.Code && await db.ItemVariantAttributes.AnyAsync(a => a.ValueId == row.Id, ct))
        {
            return ItemErrors.AttributeValueCodeLocked;
        }

        Result updated = row.Update(value, code, command.SortOrder);
        if (updated.IsFailure)
        {
            return updated;
        }

        row.SetActiveFlag(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
