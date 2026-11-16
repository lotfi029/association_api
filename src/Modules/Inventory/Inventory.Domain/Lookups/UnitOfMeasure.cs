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

    private UnitOfMeasure(string code, string nameAr, string? symbol, bool allowsFractions)
    {
        Code = code;
        NameAr = nameAr;
        Symbol = symbol;
        AllowsFractions = allowsFractions;
    }

    /// <summary>J (D-6, D-8): server-generated <c>UOM-0001</c>, immutable, unique.</summary>
    public string Code { get; private set; } = null!;

    public string NameAr { get; private set; } = null!;
    public string? Symbol { get; private set; }
    public bool AllowsFractions { get; private set; } = true;

    public static Result<UnitOfMeasure> Create(string code, string nameAr, string? symbol, bool allowsFractions)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        return DomainErrors.Blank(nameAr) ? DomainErrors.NameRequired : new UnitOfMeasure(code, nameAr, symbol, allowsFractions);
    }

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

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
