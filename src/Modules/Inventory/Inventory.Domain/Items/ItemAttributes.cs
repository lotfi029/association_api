using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Items;

/// <summary>INV3 (ERD §3, D6): an attribute a template's variants set - Brand, Pack, Size.</summary>
internal sealed class ItemAttribute : Entity, IAuditable
{
    private ItemAttribute()
    {
    }

    private ItemAttribute(string code, string nameAr)
    {
        Code = code;
        NameAr = nameAr;
    }

    /// <summary>J (D-6): server-generated <c>ATT-0001</c>, immutable.</summary>
    public string Code { get; private set; } = null!;

    public string NameAr { get; private set; } = null!;

    public static Result<ItemAttribute> Create(string code, string nameAr)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        return DomainErrors.Blank(nameAr) ? DomainErrors.NameRequired : new ItemAttribute(code, nameAr.Trim());
    }

    public Result Rename(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr.Trim();
        return Result.Success();
    }

    /// <summary>J (D-7): the display order - unique within its scope (a deferrable unique constraint; JUniqueOrder).</summary>
    public int SortOrder { get; private set; }

    public Result SetSortOrder(int sortOrder)
    {
        if (sortOrder < 1)
        {
            return DomainErrors.ValueOutOfRange;
        }

        SortOrder = sortOrder;
        return Result.Success();
    }

    public void SetActiveFlag(bool isActive) => SetActive(isActive);
}

/// <summary>INV3 (ERD §3): one value of an attribute - "5 kg" with code "5K", used in variant codes.</summary>
internal sealed class ItemAttributeValue : Entity, IAuditable
{
    private ItemAttributeValue()
    {
    }

    private ItemAttributeValue(Guid attributeId, string value, string code, int sortOrder)
    {
        AttributeId = attributeId;
        Value = value;
        Code = code;
        SortOrder = sortOrder;
    }

    public Guid AttributeId { get; private set; }
    public string Value { get; private set; } = null!;
    public string Code { get; private set; } = null!;
    public int SortOrder { get; private set; }

    public static Result<ItemAttributeValue> Create(Guid attributeId, string value, string code, int sortOrder)
    {
        if (attributeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(value) || DomainErrors.Blank(code))
        {
            return DomainErrors.ValueRequired;
        }

        return new ItemAttributeValue(attributeId, value.Trim(), code.Trim().ToUpperInvariant(), sortOrder);
    }

    public Result Update(string value, string code, int sortOrder)
    {
        if (DomainErrors.Blank(value) || DomainErrors.Blank(code))
        {
            return DomainErrors.ValueRequired;
        }

        Value = value.Trim();
        Code = code.Trim().ToUpperInvariant();
        if (sortOrder > 0)
        {
            SortOrder = sortOrder;
        }

        return Result.Success();
    }

    /// <summary>J (D-7): unique per attribute (deferrable constraint).</summary>
    public Result SetSortOrder(int sortOrder)
    {
        if (sortOrder < 1)
        {
            return DomainErrors.ValueOutOfRange;
        }

        SortOrder = sortOrder;
        return Result.Success();
    }

    public void SetActiveFlag(bool isActive) => SetActive(isActive);
}

/// <summary>INV3 (ERD §3): an attribute the template's variants must set.</summary>
internal sealed class ItemTemplateAttribute
{
    private ItemTemplateAttribute()
    {
    }

    public Guid TemplateId { get; private set; }
    public Guid AttributeId { get; private set; }
    public int SortOrder { get; private set; }

    public static Result<ItemTemplateAttribute> Create(Guid templateId, Guid attributeId, int sortOrder) =>
        templateId == Guid.Empty || attributeId == Guid.Empty
            ? DomainErrors.IdRequired
            : new ItemTemplateAttribute { TemplateId = templateId, AttributeId = attributeId, SortOrder = sortOrder };
}

/// <summary>INV3 (ERD §3): the value a variant sets for one attribute.</summary>
internal sealed class ItemVariantAttribute
{
    private ItemVariantAttribute()
    {
    }

    public Guid ItemId { get; private set; }
    public Guid AttributeId { get; private set; }
    public Guid ValueId { get; private set; }

    public static Result<ItemVariantAttribute> Create(Guid itemId, Guid attributeId, Guid valueId) =>
        itemId == Guid.Empty || attributeId == Guid.Empty || valueId == Guid.Empty
            ? DomainErrors.IdRequired
            : new ItemVariantAttribute { ItemId = itemId, AttributeId = attributeId, ValueId = valueId };
}
