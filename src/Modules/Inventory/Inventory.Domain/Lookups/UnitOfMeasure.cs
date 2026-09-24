using SharedKernel;

namespace Inventory.Domain.Lookups;

/// <summary>FR-UOM-001/002. <see cref="AllowsFractions"/> gates whether a product carrying this
/// unit accepts a non-integer quantity (N3).</summary>
internal sealed class UnitOfMeasure : Entity, IAuditable
{
    private UnitOfMeasure()
    {
    }

    private UnitOfMeasure(string nameAr, string? nameEn, string? symbol, bool allowsFractions)
    {
        NameAr = nameAr;
        NameEn = nameEn;
        Symbol = symbol;
        AllowsFractions = allowsFractions;
    }

    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
    public string? Symbol { get; private set; }
    public bool AllowsFractions { get; private set; } = true;

    public static UnitOfMeasure Create(string nameAr, string? nameEn, string? symbol, bool allowsFractions) =>
        !string.IsNullOrWhiteSpace(nameAr)
            ? new UnitOfMeasure(nameAr, nameEn, symbol, allowsFractions)
            : throw new ArgumentException("Unit of measure name (Arabic) is required.", nameof(nameAr));

    public void Update(string nameAr, string? nameEn, string? symbol, bool allowsFractions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        NameEn = nameEn;
        Symbol = symbol;
        AllowsFractions = allowsFractions;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
