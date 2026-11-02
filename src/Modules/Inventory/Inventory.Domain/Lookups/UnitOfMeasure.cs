using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Lookups;

/// <summary>FR-UOM-001/002. <see cref="AllowsFractions"/> gates whether a product carrying this
/// unit accepts a non-integer quantity (N3).</summary>
internal sealed class UnitOfMeasure : Entity, IAuditable
{
    private UnitOfMeasure()
    {
    }

    private UnitOfMeasure(string nameAr, string? symbol, bool allowsFractions)
    {
        NameAr = nameAr;
        Symbol = symbol;
        AllowsFractions = allowsFractions;
    }

    public string NameAr { get; private set; } = null!;
    public string? Symbol { get; private set; }
    public bool AllowsFractions { get; private set; } = true;

    public static Result<UnitOfMeasure> Create(string nameAr, string? symbol, bool allowsFractions) =>
        DomainErrors.Blank(nameAr) ? DomainErrors.NameRequired : new UnitOfMeasure(nameAr, symbol, allowsFractions);

    public Result Update(string nameAr, string? symbol, bool allowsFractions)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;
        Symbol = symbol;
        AllowsFractions = allowsFractions;

        return Result.Success();
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
