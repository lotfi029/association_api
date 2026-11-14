using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Masters;

/// <summary>KV2 (BRD RC-2): an item (or an item template) of a recipe version, with its quantity in a unit that converts to
/// the item's stock unit (V3). <see cref="ConversionFactor"/> is that unit's factor, frozen when the line is added, so a
/// requirement is always <c>Qty × factor</c> stock units.</summary>
internal sealed class RecipeVersionIngredient : Entity
{
    private RecipeVersionIngredient()
    {
    }

    public Guid VersionId { get; private set; }
    public Guid ItemId { get; private set; }
    public Guid UomId { get; private set; }
    public decimal ConversionFactor { get; private set; }
    public decimal Qty { get; private set; }
    public string? Notes { get; private set; }

    public decimal StockQty => Qty * ConversionFactor;

    public static Result<RecipeVersionIngredient> Create(Guid versionId, Guid itemId, Guid uomId, decimal conversionFactor, decimal qty, string? notes)
    {
        if (versionId == Guid.Empty || itemId == Guid.Empty || uomId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (qty <= 0 || conversionFactor <= 0)
        {
            return RecipeErrors.QuantityRequired;
        }

        return new RecipeVersionIngredient
        {
            VersionId = versionId,
            ItemId = itemId,
            UomId = uomId,
            ConversionFactor = conversionFactor,
            Qty = qty,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
        };
    }

    public Result Update(Guid uomId, decimal conversionFactor, decimal qty, string? notes)
    {
        if (qty <= 0 || conversionFactor <= 0)
        {
            return RecipeErrors.QuantityRequired;
        }

        UomId = uomId;
        ConversionFactor = conversionFactor;
        Qty = qty;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        return Result.Success();
    }
}
