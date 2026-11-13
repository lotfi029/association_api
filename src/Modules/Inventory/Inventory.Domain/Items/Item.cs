using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Items;

/// <summary>
/// INV3 (ERD §3): one row per catalogue item - a plain item, a template ("Rice", never stocked, never on a document) or
/// a variant of a template ("Rice – Doha – 5 kg", VariantOfId + VariantKey). A lending item (D15) is the same row with
/// <see cref="IsLendable"/>; it is stocked as individual units. The stock unit is the unit of every ledger row and balance.
/// </summary>
internal sealed class Item : Entity, IAuditable
{
    private Item()
    {
    }

    private Item(string code, string nameAr, Guid itemGroupId, Guid stockUomId, bool isTemplate, string? description)
    {
        Code = code;
        NameAr = nameAr;
        ItemGroupId = itemGroupId;
        StockUomId = stockUomId;
        IsTemplate = isTemplate;
        Description = description;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public Guid ItemGroupId { get; private set; }

    /// <summary>The stock unit - locked once the item has ledger rows (Item.UomLocked).</summary>
    public Guid StockUomId { get; private set; }

    public bool IsTemplate { get; private set; }

    /// <summary>The template this variant belongs to; null for a template or a plain item (CK_Items_Kind).</summary>
    public Guid? VariantOfId { get; private set; }

    /// <summary>The variant's sorted value ids, unique per template (UX_Items_VariantKey).</summary>
    public string? VariantKey { get; private set; }

    public bool IsLendable { get; private set; }
    public int? DefaultLoanDays { get; private set; }
    public string? Description { get; private set; }

    public bool IsVariant => VariantOfId is not null;

    // INV3-P2 SHIM: read-only aliases so the pre-V3 stock code (StockEntries, StockCounts, batches) keeps compiling until
    // P3 deletes it. Not mapped (ItemConfiguration ignores them). No batch tracking and no expiry in V3 (D12).
    public string Sku => Code;
    public Guid CategoryId => ItemGroupId;
    public Guid? UnitOfMeasureId => StockUomId;
    public bool IsBatchTracked => false;
    public int? ShelfLifeDays => null;

    public void SetDefaultUnitIfMissing(Guid unitOfMeasureId) => _ = unitOfMeasureId;

    public static Result<Item> CreatePlain(string code, string nameAr, Guid itemGroupId, Guid stockUomId, string? description) =>
        Validate(code, nameAr, itemGroupId, stockUomId) is { } error
            ? error
            : new Item(code, nameAr, itemGroupId, stockUomId, isTemplate: false, description);

    public static Result<Item> CreateTemplate(string code, string nameAr, Guid itemGroupId, Guid stockUomId, string? description) =>
        Validate(code, nameAr, itemGroupId, stockUomId) is { } error
            ? error
            : new Item(code, nameAr, itemGroupId, stockUomId, isTemplate: true, description);

    /// <summary>A variant copies the template's group, stock unit and lending flag (D16).</summary>
    public static Result<Item> CreateVariant(Item template, string code, string nameAr, string variantKey)
    {
        if (!template.IsTemplate)
        {
            return ItemErrors.VariantTemplateRequired;
        }

        if (DomainErrors.Blank(variantKey))
        {
            return DomainErrors.ValueRequired;
        }

        if (Validate(code, nameAr, template.ItemGroupId, template.StockUomId) is { } error)
        {
            return error;
        }

        return new Item(code, nameAr, template.ItemGroupId, template.StockUomId, isTemplate: false, template.Description)
        {
            VariantOfId = template.Id,
            VariantKey = variantKey,
            IsLendable = template.IsLendable,
            DefaultLoanDays = template.DefaultLoanDays,
        };
    }

    private static Error? Validate(string code, string nameAr, Guid itemGroupId, Guid stockUomId)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return itemGroupId == Guid.Empty || stockUomId == Guid.Empty ? DomainErrors.IdRequired : null;
    }

    /// <summary>The caller has checked <c>Item.UomLocked</c> when the stock unit changes.</summary>
    public Result Update(string nameAr, Guid itemGroupId, Guid stockUomId, string? description)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (itemGroupId == Guid.Empty || stockUomId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        NameAr = nameAr;
        ItemGroupId = itemGroupId;
        StockUomId = stockUomId;
        Description = description;
        return Result.Success();
    }

    /// <summary>D15/D16: the caller has checked the lock (no ledger rows, no units) and the whole-unit rule.</summary>
    public Result SetLendable(bool isLendable, int? defaultLoanDays)
    {
        if (defaultLoanDays is < 1 or > 3650 || isLendable && defaultLoanDays is null)
        {
            return DomainErrors.ValueOutOfRange;
        }

        IsLendable = isLendable;
        DefaultLoanDays = isLendable ? defaultLoanDays : null;
        return Result.Success();
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
