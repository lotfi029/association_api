using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Application.Features.Categories;
using Inventory.Application.Features.Reports;
using Inventory.Contracts;
using Inventory.Contracts.Items;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Items;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Items;

internal static class ItemKinds
{
    public const string Plain = "Plain";
    public const string Template = "Template";
    public const string Variant = "Variant";

    /// <summary>INV3-W AF-2: Plain + Variant - the items a document line can hold (never a template, D4).</summary>
    public const string Stock = "Stock";

    public static string Of(bool isTemplate, Guid? variantOfId) => isTemplate ? Template : variantOfId is null ? Plain : Variant;
}

internal sealed class GetItemsValidator : AbstractValidator<GetItemsQuery>
{
    public GetItemsValidator()
    {
        RuleFor(q => q.Kind).Must(k => k is null || k.ToLowerInvariant() is "plain" or "template" or "variant" or "stock" or "main")
            .WithMessage("النوع: plain أو template أو variant أو stock أو main.");
        RuleFor(q => q.Ids).Must(ids => ids is null || ids.Count <= 200).WithMessage("لا يزيد عدد المعرفات عن 200.");
        RuleFor(q => q.Search).MaximumLength(100);
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

internal sealed class GetItemsHandler(InventoryDbContext db, IWarehouseContext warehouses) : IQueryHandler<GetItemsQuery, IReadOnlyList<ItemSummary>>
{
    public async Task<Result<IReadOnlyList<ItemSummary>>> HandleAsync(GetItemsQuery query, CancellationToken ct = default)
    {
        IQueryable<Item> items = db.Items.AsNoTracking();
        if (query.Ids is { Count: > 0 } ids)
        {
            // AF-2: name resolution never filters (R1) - an inactive item or a template on an old row still has a name.
            Guid[] wanted = [.. ids.Distinct()];
            items = items.Where(i => wanted.Contains(i.Id));
            return Result.Success<IReadOnlyList<ItemSummary>>(await Project(items).ToPagedListAsync(null, null, ct));
        }

        if (query.Active is { } active)
        {
            items = items.Where(i => i.IsActive == active);
        }
        else if (!query.IncludeInactive)
        {
            items = items.Where(i => i.IsActive);
        }

        if (await CategoryTree.FilterIdsAsync(db, query.GroupId, query.IncludeSubgroups, ct) is { } groupIds)
        {
            items = items.Where(i => groupIds.Contains(i.ItemGroupId));
        }

        // A template stands for its variants in these lists, so a variant's name or code finds it.
        bool byVariant = query.Kind?.ToLowerInvariant() is "main" or "template";
        switch (query.Kind?.ToLowerInvariant())
        {
            case "main":
                items = items.Where(i => i.VariantOfId == null);
                break;
            case "plain":
                items = items.Where(i => !i.IsTemplate && i.VariantOfId == null);
                break;
            case "template":
                items = items.Where(i => i.IsTemplate);
                break;
            case "variant":
                items = items.Where(i => i.VariantOfId != null);
                break;
            case "stock":
                // ITEM-ATTR: every item holds stock now - an item with attributes too.
                break;
        }

        if (query.TemplateId is { } templateId)
        {
            items = items.Where(i => i.VariantOfId == templateId);
        }

        if (query.Lendable is { } lendable)
        {
            items = items.Where(i => i.IsLendable == lendable);
        }

        if (query.BelowMinimum)
        {
            IQueryable<Guid> low = LowStock.ItemIds(db, warehouses);
            items = items.Where(i => low.Contains(i.Id) || db.Items.Any(v => v.VariantOfId == i.Id && v.IsActive && low.Contains(v.Id)));
        }

        if (LikePattern.Contains(query.Search) is { } pattern)
        {
            items = items.Where(i => EF.Functions.ILike(i.Code, pattern, LikePattern.EscapeChar) || EF.Functions.ILike(i.NameAr, pattern, LikePattern.EscapeChar)
                || byVariant && db.Items.Any(v => v.VariantOfId == i.Id
                    && (EF.Functions.ILike(v.Code, pattern, LikePattern.EscapeChar) || EF.Functions.ILike(v.NameAr, pattern, LikePattern.EscapeChar))));
        }

        PagedList<ItemSummary> page = await Project(items).ToPagedListAsync(query.Page, query.PageSize, ct);
        return Result.Success<IReadOnlyList<ItemSummary>>(page);
    }

    private IQueryable<ItemSummary> Project(IQueryable<Item> items) =>
        items.OrderBy(i => i.Code).ThenBy(i => i.Id)
            .Select(i => new ItemSummary(
                i.Id, i.Code, i.NameAr, i.ItemGroupId, i.StockUomId,
                i.IsTemplate ? ItemKinds.Template : i.VariantOfId == null ? ItemKinds.Plain : ItemKinds.Variant,
                i.VariantOfId, i.IsLendable, i.DefaultLoanDays, i.Description, i.IsActive,
                i.IsTemplate ? db.Items.Count(v => v.VariantOfId == i.Id) : 0));
}

internal sealed class GetItemHandler(InventoryDbContext db) : IQueryHandler<GetItemQuery, ItemDetail>
{
    public async Task<Result<ItemDetail>> HandleAsync(GetItemQuery query, CancellationToken ct = default)
    {
        Item? item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == query.Id, ct);
        if (item is null)
        {
            return Result.Failure<ItemDetail>(ProductErrors.NotFound);
        }

        Guid templateId = item.VariantOfId ?? item.Id;
        List<ItemAttributeRef> attributes = await (
            from ta in db.ItemTemplateAttributes.AsNoTracking()
            join a in db.ItemAttributes.AsNoTracking() on ta.AttributeId equals a.Id
            where ta.TemplateId == templateId
            orderby ta.SortOrder
            select new ItemAttributeRef(a.Id, a.NameAr, ta.SortOrder, a.IsUnit,
                db.ItemVariantAttributes.Any(va => va.AttributeId == a.Id && db.Items.Any(v => v.Id == va.ItemId && v.VariantOfId == templateId))))
            .ToListAsync(ct);
        List<ItemVariantValueRef> values = await (
            from va in db.ItemVariantAttributes.AsNoTracking()
            join a in db.ItemAttributes.AsNoTracking() on va.AttributeId equals a.Id
            join v in db.ItemAttributeValues.AsNoTracking() on va.ValueId equals v.Id
            where va.ItemId == item.Id
            select new ItemVariantValueRef(a.Id, a.NameAr, v.Id, v.Value, v.Code)).ToListAsync(ct);
        int variants = item.IsTemplate ? await db.Items.CountAsync(v => v.VariantOfId == item.Id, ct) : 0;
        IReadOnlyList<ResolvableUom> uoms = await ItemUomList.ForAsync(db, item.Id, ct);
        List<Guid> family = item.IsTemplate ? [item.Id, .. await db.Items.Where(v => v.VariantOfId == item.Id).Select(v => v.Id).ToListAsync(ct)] : [item.Id];
        bool moved = await ItemUsage.HasMovementsAsync(db, family, ct);

        return new ItemDetail(
            new ItemSummary(item.Id, item.Code, item.NameAr, item.ItemGroupId, item.StockUomId, ItemKinds.Of(item.IsTemplate, item.VariantOfId),
                item.VariantOfId, item.IsLendable, item.DefaultLoanDays, item.Description, item.IsActive, variants),
            attributes, values, uoms, variants, UomLocked: moved, LendableLocked: moved);
    }
}

internal sealed class GetItemUomsHandler(InventoryDbContext db) : IQueryHandler<GetItemUomsQuery, IReadOnlyList<ResolvableUom>>
{
    public async Task<Result<IReadOnlyList<ResolvableUom>>> HandleAsync(GetItemUomsQuery query, CancellationToken ct = default) =>
        !await db.Items.AnyAsync(i => i.Id == query.ItemId, ct)
            ? Result.Failure<IReadOnlyList<ResolvableUom>>(ProductErrors.NotFound)
            : Result.Success(await ItemUomList.ForAsync(db, query.ItemId, ct));
}

/// <summary>Every active unit a line can use for an item, each resolved through <see cref="UomResolver"/> (the stock unit
/// first, then by name). Units with no conversion are left out.</summary>
internal static class ItemUomList
{
    public static async Task<IReadOnlyList<ResolvableUom>> ForAsync(InventoryDbContext db, Guid itemId, CancellationToken ct)
    {
        Result<ItemConversionData> data = await ItemConversions.LoadAsync(db, itemId, ct);
        if (data.IsFailure)
        {
            return [];
        }

        var units = await db.UnitsOfMeasure.AsNoTracking().Where(u => u.IsActive || u.Id == data.Value!.StockUomId)
            .Select(u => new { u.Id, u.NameAr }).ToListAsync(ct);
        List<ResolvableUom> rows = [];
        foreach (var unit in units)
        {
            Result<UomFactor> factor = data.Value!.Resolve(unit.Id);
            if (factor.IsSuccess)
            {
                rows.Add(new ResolvableUom(unit.Id, unit.NameAr, factor.Value.Factor, factor.Value.Source.ToString()));
            }
        }

        return [.. rows.OrderBy(r => r.Source == nameof(UomFactorSource.Stock) ? 0 : 1).ThenBy(r => r.NameAr, StringComparer.Ordinal)];
    }
}

internal sealed class GetReorderLevelsHandler(InventoryDbContext db) : IQueryHandler<GetReorderLevelsQuery, IReadOnlyList<ReorderLevelItem>>
{
    public async Task<Result<IReadOnlyList<ReorderLevelItem>>> HandleAsync(GetReorderLevelsQuery query, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<ReorderLevelItem>>(await db.ItemReorderLevels.AsNoTracking()
            .Where(l => l.ItemId == query.ItemId).OrderBy(l => l.WarehouseId)
            .Select(l => new ReorderLevelItem(l.WarehouseId, l.MinQty)).ToListAsync(ct));
}

internal sealed class TestUomConversionValidator : AbstractValidator<TestUomConversionQuery>
{
    public TestUomConversionValidator() => RuleFor(q => q.Qty).GreaterThan(0).When(q => q.Qty is not null).LessThanOrEqualTo(1_000_000_000);
}

/// <summary>The prototype's "try it": resolve the unit for the item and, with a quantity, show the stock quantity.</summary>
internal sealed class TestUomConversionHandler(InventoryDbContext db) : IQueryHandler<TestUomConversionQuery, UomConversionTest>
{
    public async Task<Result<UomConversionTest>> HandleAsync(TestUomConversionQuery query, CancellationToken ct = default)
    {
        Result<ItemConversionData> data = await ItemConversions.LoadAsync(db, query.ItemId, ct);
        if (data.IsFailure)
        {
            return Result.Failure<UomConversionTest>(data.Error);
        }

        Result<UomFactor> factor = data.Value!.Resolve(query.UomId);
        if (factor.IsFailure)
        {
            return Result.Failure<UomConversionTest>(factor.Error);
        }

        decimal? stockQty = query.Qty is { } qty ? Math.Round(qty * factor.Value.Factor, 3, MidpointRounding.AwayFromZero) : null;
        return new UomConversionTest(query.ItemId, query.UomId, data.Value.StockUomId, factor.Value.Factor, factor.Value.Source.ToString(), query.Qty, stockQty);
    }
}
