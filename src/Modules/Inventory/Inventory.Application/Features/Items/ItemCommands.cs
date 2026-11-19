using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts.Items;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Items;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Items;

internal sealed class CreateItemValidator : AbstractValidator<CreateItemCommand>
{
    public CreateItemValidator()
    {
        RuleFor(c => c.Code).MaximumLength(40).Matches("^[A-Za-z0-9_-]*$").WithMessage("الكود: حروف لاتينية وأرقام و - و _ فقط.");
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الصنف مطلوب.").MaximumLength(200);
        RuleFor(c => c.ItemGroupId).NotEmpty().WithMessage("القسم مطلوب.");
        RuleFor(c => c.StockUomId).NotEmpty().WithMessage("وحدة المخزون مطلوبة.");
        RuleFor(c => c.Description).MaximumLength(500);
        RuleFor(c => c.AttributeIds).Must(a => a is null || a.Count <= 5).WithMessage("خمس سمات على الأكثر.");
        // INV3-UA (L1): the same rule as SetItemLendableValidator.
        RuleFor(c => c.DefaultLoanDays).NotNull().When(c => c.IsLendable).WithMessage("مدة الإعارة الافتراضية مطلوبة.")
            .InclusiveBetween(1, 3650).WithMessage("مدة الإعارة من 1 إلى 3650 يومًا.");
        RuleFor(c => c.DefaultLoanDays).Null().When(c => !c.IsLendable).WithMessage("مدة الإعارة تُحدد لصنف الإعارة فقط.");
    }
}

internal sealed class CreateItemHandler(InventoryDbContext db) : ICommandHandler<CreateItemCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateItemCommand command, CancellationToken ct = default)
    {
        if (await ItemRules.CheckMastersAsync(db, command.ItemGroupId, command.StockUomId, ct) is { } masterError)
        {
            return Result.Failure<Guid>(masterError);
        }

        // ITEM-ATTR: an item is a template when it names attributes - there is no separate «قالب بمتغيرات» choice.
        List<Guid> attributeIds = [.. (command.AttributeIds ?? []).Distinct()];
        bool isTemplate = attributeIds.Count > 0;
        if (isTemplate)
        {
            List<bool> picked = await db.ItemAttributes.Where(a => attributeIds.Contains(a.Id) && a.IsActive).Select(a => a.IsUnit).ToListAsync(ct);
            if (picked.Count != attributeIds.Count)
            {
                return Result.Failure<Guid>(ItemErrors.AttributeNotFound);
            }

            // INV3-UA (U4): at most one unit attribute.
            if (picked.Count(isUnit => isUnit) > 1)
            {
                return Result.Failure<Guid>(ItemErrors.UnitAttributeDuplicate);
            }
        }

        // INV3-UA (L3): a lending item's stock unit takes no fractions - for a unit-attribute template this is its own default
        // unit; each variant's unit is checked when the variants are made (L4).
        if (command.IsLendable && await ItemRules.AllowsFractionsAsync(db, command.StockUomId, ct))
        {
            return Result.Failure<Guid>(ItemErrors.LendableNeedsWholeUnit);
        }

        string code = string.IsNullOrWhiteSpace(command.Code)
            ? await DocumentNumbering.NextAsync(db, "sku_number_seq", "ITM", 5, "-", ct)
            : command.Code.Trim().ToUpperInvariant();
        if (await db.Items.AnyAsync(i => i.Code == code, ct))
        {
            return Result.Failure<Guid>(ProductErrors.SkuTaken);
        }

        Result<Item> created = (isTemplate
            ? Item.CreateTemplate(code, command.NameAr.Trim(), command.ItemGroupId, command.StockUomId, command.Description)
            : Item.CreatePlain(code, command.NameAr.Trim(), command.ItemGroupId, command.StockUomId, command.Description)).AddTo(db.Items);
        if (created.IsFailure)
        {
            return Result.Failure<Guid>(created.Error);
        }

        Item item = created.Value!;
        // INV3-UA (L5): a new item has no ledger rows, so there is nothing to lock.
        if (command.IsLendable)
        {
            Result lendable = item.SetLendable(true, command.DefaultLoanDays);
            if (lendable.IsFailure)
            {
                return Result.Failure<Guid>(lendable.Error);
            }
        }

        for (int i = 0; i < attributeIds.Count; i++)
        {
            Result<ItemTemplateAttribute> link = ItemTemplateAttribute.Create(item.Id, attributeIds[i], i + 1).AddTo(db.ItemTemplateAttributes);
            if (link.IsFailure)
            {
                return Result.Failure<Guid>(link.Error);
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(item.Id);
    }
}

internal sealed class UpdateItemValidator : AbstractValidator<UpdateItemCommand>
{
    public UpdateItemValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الصنف مطلوب.").MaximumLength(200);
        RuleFor(c => c.ItemGroupId).NotEmpty().WithMessage("القسم مطلوب.");
        RuleFor(c => c.StockUomId).NotEmpty().WithMessage("وحدة المخزون مطلوبة.");
        RuleFor(c => c.Description).MaximumLength(500);
    }
}

/// <summary>A template's group and stock unit are copied to its variants (they never differ); a variant keeps its
/// template's. The stock unit is locked once the item - or, for a template, any variant - has moved (Item.UomLocked).
/// INV3-UA (U7): a unit-attribute template's own unit is only its default - changing it touches the template row alone
/// (no variant lock, no open-work check of the variants, no cascade); the whole-unit rule still applies to it (N3).</summary>
internal sealed class UpdateItemHandler(InventoryDbContext db) : ICommandHandler<UpdateItemCommand>
{
    public async Task<Result> HandleAsync(UpdateItemCommand command, CancellationToken ct = default)
    {
        Item? item = await db.Items.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (item is null)
        {
            return ProductErrors.NotFound;
        }

        if (item.IsVariant && (command.ItemGroupId != item.ItemGroupId || command.StockUomId != item.StockUomId))
        {
            return ItemErrors.VariantTemplateRequired;
        }

        if (await ItemRules.CheckMastersAsync(db, command.ItemGroupId, command.StockUomId, ct, item.ItemGroupId, item.StockUomId) is { } masterError)
        {
            return masterError;
        }

        bool unitTemplate = item.IsTemplate && await ItemRules.HasUnitAttributeAsync(db, item.Id, ct);
        List<Item> variants = item.IsTemplate ? await db.Items.Where(v => v.VariantOfId == item.Id).ToListAsync(ct) : [];
        // U7: the variants' units come from their unit values; the template's unit never reaches them.
        List<Item> cascade = unitTemplate ? [] : variants;
        if (command.StockUomId != item.StockUomId)
        {
            Guid[] ids = [item.Id, .. cascade.Select(v => v.Id)];
            // KV2-RV (5): the rows are held while the change is decided; a submit takes them FOR SHARE.
            await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"Items\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE").ToListAsync(ct);
            if (await ItemUsage.HasMovementsAsync(db, ids, ct))
            {
                return ItemErrors.UomLocked;
            }

            // A draft or in-transit line, or an open purchase order line, holds a quantity already converted to the old unit.
            bool inUse = await ItemUsage.HasOpenWorkAsync(db, ids, ct);
            if (inUse)
            {
                return ItemErrors.UomOpenWork;
            }

            if (item.IsLendable && await ItemRules.AllowsFractionsAsync(db, command.StockUomId, ct))
            {
                return ItemErrors.LendableNeedsWholeUnit;
            }

            if (await db.ItemUoms.AnyAsync(u => u.UomId == command.StockUomId && (u.ItemId == item.Id || cascade.Select(v => v.Id).Contains(u.ItemId)), ct))
            {
                return ItemErrors.ItemUomIsStockUnit;
            }
        }

        Result updated = item.Update(command.NameAr.Trim(), command.ItemGroupId, command.StockUomId, command.Description);
        if (updated.IsFailure)
        {
            return updated;
        }

        foreach (Item variant in variants)
        {
            Result copied = variant.Update(variant.NameAr, item.ItemGroupId, unitTemplate ? variant.StockUomId : item.StockUomId, variant.Description);
            if (copied.IsFailure)
            {
                return copied;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>A template can't be deactivated while it has active variants; a variant can't be activated under an
/// inactive template.</summary>
internal sealed class SetItemActiveHandler(InventoryDbContext db) : ICommandHandler<SetItemActiveCommand>
{
    public async Task<Result> HandleAsync(SetItemActiveCommand command, CancellationToken ct = default)
    {
        Item? item = await db.Items.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (item is null)
        {
            return ProductErrors.NotFound;
        }

        if (!command.IsActive && item.IsTemplate && await db.Items.AnyAsync(v => v.VariantOfId == item.Id && v.IsActive, ct))
        {
            return ItemErrors.TemplateHasActiveVariants;
        }

        if (command.IsActive && item.VariantOfId is { } templateId && !await db.Items.AnyAsync(t => t.Id == templateId && t.IsActive, ct))
        {
            return ItemErrors.VariantTemplateRequired;
        }

        if (command.IsActive)
        {
            item.Activate();
        }
        else
        {
            item.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class AddItemAttributeValidator : AbstractValidator<AddItemAttributeCommand>
{
    public AddItemAttributeValidator() => RuleFor(c => c.AttributeId).NotEmpty().WithMessage("السمة مطلوبة.");
}

/// <summary>
/// ITEM-ATTR (owner decision 2026-11-18): an attribute is added to an item at any time, stock on hand included, like an
/// e-commerce option. The item is only marked as having attributes (<c>IsTemplate</c>); its stock, documents and history
/// don't change, and it stays a normal stocked item (D4 "a template is never stocked" is retired). A variant takes no
/// attribute of its own. The item rows are locked FOR UPDATE first.
/// </summary>
internal sealed class AddItemAttributeHandler(InventoryDbContext db) : ICommandHandler<AddItemAttributeCommand>
{
    public async Task<Result> HandleAsync(AddItemAttributeCommand command, CancellationToken ct = default)
    {
        await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM inv."Items" WHERE "Id" = {command.ItemId} OR "VariantOfId" = {command.ItemId} ORDER BY "Id" FOR UPDATE
            """).ToListAsync(ct);
        Item? item = await db.Items.FirstOrDefaultAsync(i => i.Id == command.ItemId, ct);
        if (item is null)
        {
            return ProductErrors.NotFound;
        }

        if (item.IsVariant)
        {
            return ItemErrors.VariantNoAttributes;
        }

        var attribute = await db.ItemAttributes.Where(a => a.Id == command.AttributeId && a.IsActive)
            .Select(a => new { a.Id, a.IsUnit }).FirstOrDefaultAsync(ct);
        if (attribute is null)
        {
            return ItemErrors.AttributeNotFound;
        }

        List<ItemTemplateAttribute> current = await db.ItemTemplateAttributes.Where(t => t.TemplateId == item.Id).ToListAsync(ct);
        if (current.Any(t => t.AttributeId == attribute.Id))
        {
            return ItemErrors.AttributeAlreadyOnItem;
        }

        if (current.Count >= 5)
        {
            return ItemErrors.TooManyAttributes;
        }

        if (attribute.IsUnit && await ItemRules.HasUnitAttributeAsync(db, item.Id, ct))
        {
            return ItemErrors.UnitAttributeDuplicate;
        }

        // Nothing else changes: the item keeps its code, balance, movements, reorder levels and lending data.
        if (!item.IsTemplate)
        {
            Result made = item.MakeTemplate();
            if (made.IsFailure)
            {
                return made;
            }
        }

        int order = current.Count == 0 ? 1 : current.Max(t => t.SortOrder) + 1;
        Result<ItemTemplateAttribute> link = ItemTemplateAttribute.Create(item.Id, attribute.Id, order).AddTo(db.ItemTemplateAttributes);
        if (link.IsFailure)
        {
            return link.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>
/// ITEM-ATTR: an attribute leaves an item while no variant uses it (Item.AttributeInUse). The last one leaving a template
/// with no variants makes it a plain item again. Removing the link is a recorded BR-007 configuration exception.
/// </summary>
internal sealed class RemoveItemAttributeHandler(InventoryDbContext db) : ICommandHandler<RemoveItemAttributeCommand>
{
    public async Task<Result> HandleAsync(RemoveItemAttributeCommand command, CancellationToken ct = default)
    {
        await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM inv."Items" WHERE "Id" = {command.ItemId} OR "VariantOfId" = {command.ItemId} ORDER BY "Id" FOR UPDATE
            """).ToListAsync(ct);
        Item? item = await db.Items.FirstOrDefaultAsync(i => i.Id == command.ItemId, ct);
        if (item is null)
        {
            return ProductErrors.NotFound;
        }

        List<ItemTemplateAttribute> current = await db.ItemTemplateAttributes.Where(t => t.TemplateId == item.Id).ToListAsync(ct);
        ItemTemplateAttribute? link = current.FirstOrDefault(t => t.AttributeId == command.AttributeId);
        if (link is null)
        {
            return ItemErrors.AttributeNotOnItem;
        }

        bool inUse = await db.ItemVariantAttributes.AnyAsync(v => v.AttributeId == command.AttributeId
            && db.Items.Any(i => i.Id == v.ItemId && i.VariantOfId == item.Id), ct);
        if (inUse)
        {
            return ItemErrors.AttributeInUse;
        }

        db.ItemTemplateAttributes.Remove(link);
        if (current.Count == 1 && !await db.Items.AnyAsync(v => v.VariantOfId == item.Id, ct))
        {
            Result plain = item.MakePlain();
            if (plain.IsFailure)
            {
                return plain;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetItemLendableValidator : AbstractValidator<SetItemLendableCommand>
{
    public SetItemLendableValidator() => RuleFor(c => c.DefaultLoanDays).NotNull().When(c => c.IsLendable).WithMessage("مدة الإعارة الافتراضية مطلوبة.")
            .InclusiveBetween(1, 3650).WithMessage("مدة الإعارة من 1 إلى 3650 يومًا.");
}

/// <summary>
/// D15/D16: the flag is set on a plain item or a template (copied to every variant; a variant is refused with
/// Variant.LendableFromTemplate). Locked once the item or any variant has ledger rows or units (Item.LendableLocked).
/// A lending item's stock unit must not allow fractions (Item.LendableNeedsWholeUnit). The item rows are locked FOR
/// UPDATE first, so a concurrent first movement can't slip between the check and the change.
/// </summary>
internal sealed class SetItemLendableHandler(InventoryDbContext db) : ICommandHandler<SetItemLendableCommand>
{
    public async Task<Result> HandleAsync(SetItemLendableCommand command, CancellationToken ct = default)
    {
        await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM inv."Items" WHERE "Id" = {command.Id} OR "VariantOfId" = {command.Id} ORDER BY "Id" FOR UPDATE
            """).ToListAsync(ct);
        Item? item = await db.Items.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (item is null)
        {
            return ProductErrors.NotFound;
        }

        if (item.IsVariant)
        {
            return ItemErrors.VariantLendableFromTemplate;
        }

        if (item.IsLendable == command.IsLendable && item.DefaultLoanDays == command.DefaultLoanDays)
        {
            return Result.Success();
        }

        List<Item> variants = item.IsTemplate ? await db.Items.Where(v => v.VariantOfId == item.Id).ToListAsync(ct) : [];
        if (item.IsLendable != command.IsLendable && await ItemUsage.HasMovementsAsync(db, [item.Id, .. variants.Select(v => v.Id)], ct))
        {
            return ItemErrors.LendableLocked;
        }

        // INV3-UA (L4): every variant's own unit too - a unit-attribute template's variants each have their own.
        if (command.IsLendable)
        {
            List<Guid> units = [.. variants.Select(v => v.StockUomId).Append(item.StockUomId).Distinct()];
            if (await db.UnitsOfMeasure.AnyAsync(u => units.Contains(u.Id) && u.AllowsFractions, ct))
            {
                return ItemErrors.LendableNeedsWholeUnit;
            }
        }

        foreach (Item target in variants.Prepend(item))
        {
            Result set = target.SetLendable(command.IsLendable, command.DefaultLoanDays);
            if (set.IsFailure)
            {
                return set;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class AddItemUomValidator : AbstractValidator<AddItemUomCommand>
{
    public AddItemUomValidator() =>
        RuleFor(c => c.Factor).GreaterThan(0).WithMessage("المعامل يجب أن يكون أكبر من صفر.").PrecisionScale(28, 10, true);
}

/// <summary>An item's own conversion (Carton = 12). Not the stock unit, one per unit. Copied to nothing: a template's
/// conversion is the template's own (its variants are separate items).</summary>
internal sealed class AddItemUomHandler(InventoryDbContext db) : ICommandHandler<AddItemUomCommand>
{
    public async Task<Result> HandleAsync(AddItemUomCommand command, CancellationToken ct = default)
    {
        Item? item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == command.ItemId, ct);
        if (item is null)
        {
            return ProductErrors.NotFound;
        }

        if (command.UomId == item.StockUomId)
        {
            return ItemErrors.ItemUomIsStockUnit;
        }

        if (!await db.UnitsOfMeasure.AnyAsync(u => u.Id == command.UomId && u.IsActive, ct))
        {
            return ItemErrors.UomNotFound;
        }

        ItemUom? existing = await db.ItemUoms.FirstOrDefaultAsync(u => u.ItemId == command.ItemId && u.UomId == command.UomId, ct);
        if (existing is not null)
        {
            return ItemErrors.ItemUomDuplicate;
        }

        Result<ItemUom> added = ItemUom.Create(command.ItemId, command.UomId, command.Factor).AddTo(db.ItemUoms);
        if (added.IsFailure)
        {
            return added.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>BR-007 exception (recorded): an item conversion is configuration, not a business fact - every document line
/// freezes the factor it used, so removing the row rewrites no history.</summary>
internal sealed class RemoveItemUomHandler(InventoryDbContext db) : ICommandHandler<RemoveItemUomCommand>
{
    public async Task<Result> HandleAsync(RemoveItemUomCommand command, CancellationToken ct = default)
    {
        ItemUom? row = await db.ItemUoms.FirstOrDefaultAsync(u => u.ItemId == command.ItemId && u.UomId == command.UomId, ct);
        if (row is null)
        {
            return ItemErrors.ItemUomNotFound;
        }

        db.ItemUoms.Remove(row);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetReorderLevelValidator : AbstractValidator<SetReorderLevelCommand>
{
    public SetReorderLevelValidator()
    {
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.MinQty).GreaterThanOrEqualTo(0).WithMessage("حد الطلب لا يكون سالبًا.").LessThanOrEqualTo(1_000_000_000).PrecisionScale(18, 3, true);
    }
}

internal sealed class SetReorderLevelHandler(InventoryDbContext db) : ICommandHandler<SetReorderLevelCommand>
{
    public async Task<Result> HandleAsync(SetReorderLevelCommand command, CancellationToken ct = default)
    {
        Item? item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == command.ItemId, ct);
        if (item is null)
        {
            return ProductErrors.NotFound;
        }

        if (!await db.Warehouses.AnyAsync(w => w.Id == command.WarehouseId, ct))
        {
            return WarehouseErrors.NotFound;
        }

        ItemReorderLevel? level = await db.ItemReorderLevels.FirstOrDefaultAsync(l => l.ItemId == command.ItemId && l.WarehouseId == command.WarehouseId, ct);
        Result result = level is null
            ? ItemReorderLevel.Create(command.ItemId, command.WarehouseId, command.MinQty).AddTo(db.ItemReorderLevels)
            : level.SetMinQty(command.MinQty);
        if (result.IsFailure)
        {
            return result;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Shared item rules.</summary>
internal static class ItemRules
{
    public static async Task<Error?> CheckMastersAsync(
        InventoryDbContext db, Guid groupId, Guid uomId, CancellationToken ct, Guid? currentGroupId = null, Guid? currentUomId = null)
    {
        if (groupId != currentGroupId && !await db.ItemGroups.AnyAsync(g => g.Id == groupId && g.IsActive, ct))
        {
            return ItemErrors.GroupNotFound;
        }

        if (uomId != currentUomId && !await db.UnitsOfMeasure.AnyAsync(u => u.Id == uomId && u.IsActive, ct))
        {
            return ItemErrors.UomNotFound;
        }

        return null;
    }

    public static Task<bool> AllowsFractionsAsync(InventoryDbContext db, Guid uomId, CancellationToken ct) =>
        db.UnitsOfMeasure.Where(u => u.Id == uomId).Select(u => u.AllowsFractions).FirstOrDefaultAsync(ct);

    /// <summary>INV3-UA: the template names a unit attribute (U4: at most one).</summary>
    public static Task<bool> HasUnitAttributeAsync(InventoryDbContext db, Guid templateId, CancellationToken ct) =>
        db.ItemTemplateAttributes.Where(t => t.TemplateId == templateId)
            .Join(db.ItemAttributes, t => t.AttributeId, a => a.Id, (t, a) => a.IsUnit)
            .AnyAsync(isUnit => isUnit, ct);
}
