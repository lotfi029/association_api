using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Items;

internal sealed class ItemAttribute : Entity, IAuditable
{
    private ItemAttribute()
    {
    }

    private ItemAttribute(string code, string nameAr, bool isUnit)
    {
        Code = code;
        NameAr = nameAr;
        IsUnit = isUnit;
    }

    /// <summary>J (D-6): server-generated <c>ATT-0001</c>, immutable.</summary>
    public string Code { get; private set; } = null!;

    public string NameAr { get; private set; } = null!;

    /// <summary>INV3-UA (U1): a unit attribute - each value names a unit of measure, the variant's stock unit (U5).</summary>
    public bool IsUnit { get; private set; }

    public static Result<ItemAttribute> Create(string code, string nameAr, bool isUnit = false)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        return DomainErrors.Blank(nameAr) ? DomainErrors.NameRequired : new ItemAttribute(code, nameAr.Trim(), isUnit);
    }

    /// <summary>U3: the caller has checked the attribute has no values (<c>ItemAttribute.KindLocked</c>).</summary>
    public void SetUnit(bool isUnit) => IsUnit = isUnit;

    public Result Rename(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr.Trim();
        return Result.Success();
    }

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
