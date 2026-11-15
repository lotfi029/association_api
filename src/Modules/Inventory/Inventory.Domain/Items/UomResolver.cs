using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Items;

/// <summary>Where a conversion factor came from (ERD §3 lookup order).</summary>
internal enum UomFactorSource
{
    Stock = 1,
    Item = 2,
    Global = 3,
    Reverse = 4,
}

/// <summary>A resolved factor: one line unit = <see cref="Factor"/> stock units.</summary>
internal readonly record struct UomFactor(decimal Factor, UomFactorSource Source);

/// <summary>One global conversion as the resolver needs it: 1 From = Factor To.</summary>
internal readonly record struct ConversionRow(Guid FromUomId, Guid ToUomId, decimal Factor);

/// <summary>
/// INV3 (plan §5, ERD §3), pure - no DbContext, no clock. The factor that turns a quantity in unit U into the item's stock
/// unit S, looked up in this order: S itself (1) → the item's own conversion (I, U) → global U→S → global S→U as
/// 1/factor → <c>Uom.NoConversion</c>. There is no chaining (kg→g→mg is not followed).
/// </summary>
internal static class UomResolver
{
    public const int FactorScale = 10;

    public static Result<UomFactor> Resolve(
        Guid stockUomId, Guid uomId, IReadOnlyDictionary<Guid, decimal> itemUoms, IReadOnlyCollection<ConversionRow> conversions)
    {
        if (uomId == stockUomId)
        {
            return new UomFactor(1m, UomFactorSource.Stock);
        }

        if (itemUoms.TryGetValue(uomId, out decimal itemFactor))
        {
            return new UomFactor(itemFactor, UomFactorSource.Item);
        }

        foreach (ConversionRow c in conversions)
        {
            if (c.FromUomId == uomId && c.ToUomId == stockUomId)
            {
                return new UomFactor(c.Factor, UomFactorSource.Global);
            }
        }

        foreach (ConversionRow c in conversions)
        {
            if (c.FromUomId == stockUomId && c.ToUomId == uomId)
            {
                return new UomFactor(Math.Round(1m / c.Factor, FactorScale, MidpointRounding.AwayFromZero), UomFactorSource.Reverse);
            }
        }

        return ItemErrors.NoConversion;
    }

    /// <summary>A quantity is whole when its unit takes no fractions (checked on the line unit and on the stock unit).</summary>
    public static bool IsWhole(decimal quantity) => quantity == decimal.Truncate(quantity);
}
