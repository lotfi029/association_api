using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Items;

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
