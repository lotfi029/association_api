using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Items;

/// <summary>
/// INV3 (ERD §3): a global conversion - 1 <see cref="FromUomId"/> = <see cref="Factor"/> <see cref="ToUomId"/>
/// (kg → g × 1000). One row per pair in either direction; the reverse is derived, never stored.
/// </summary>
internal sealed class UomConversion : Entity, IAuditable
{
    private UomConversion()
    {
    }

    public Guid FromUomId { get; private set; }
    public Guid ToUomId { get; private set; }
    public decimal Factor { get; private set; }

    public static Result<UomConversion> Create(Guid fromUomId, Guid toUomId, decimal factor)
    {
        if (fromUomId == Guid.Empty || toUomId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (fromUomId == toUomId)
        {
            return ItemErrors.ConversionSameUnit;
        }

        return factor <= 0 ? DomainErrors.ValueOutOfRange : new UomConversion { FromUomId = fromUomId, ToUomId = toUomId, Factor = factor };
    }

    public Result SetFactor(decimal factor)
    {
        if (factor <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Factor = factor;
        return Result.Success();
    }
}

/// <summary>INV3 (ERD §3): an item's own conversion - 1 <see cref="UomId"/> = <see cref="Factor"/> stock units (Carton = 12).</summary>
internal sealed class ItemUom
{
    private ItemUom()
    {
    }

    public Guid ItemId { get; private set; }
    public Guid UomId { get; private set; }
    public decimal Factor { get; private set; }

    public static Result<ItemUom> Create(Guid itemId, Guid uomId, decimal factor)
    {
        if (itemId == Guid.Empty || uomId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return factor <= 0 ? DomainErrors.ValueOutOfRange : new ItemUom { ItemId = itemId, UomId = uomId, Factor = factor };
    }

    public Result SetFactor(decimal factor)
    {
        if (factor <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Factor = factor;
        return Result.Success();
    }
}
