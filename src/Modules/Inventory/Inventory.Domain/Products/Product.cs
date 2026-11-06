using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Products;

/// <summary>FR-PRD-001. <see cref="IsBatchTracked"/> is immutable once any stock transaction
/// exists for this product (N3/N4) - not enforced here, since that check needs a
/// <c>DbContext</c> read this properties-only aggregate does not have.</summary>
internal sealed class Product : Entity, IAuditable
{
    private Product()
    {
    }

    private Product(
        string sku, string nameAr, Guid categoryId, Guid unitOfMeasureId,
        bool isBatchTracked, int? shelfLifeDays, string? description)
    {
        Sku = sku;
        NameAr = nameAr;
        CategoryId = categoryId;
        UnitOfMeasureId = unitOfMeasureId;
        IsBatchTracked = isBatchTracked;
        ShelfLifeDays = shelfLifeDays;
        Description = description;
    }

    public string Sku { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public Guid CategoryId { get; private set; }
    public Guid UnitOfMeasureId { get; private set; }
    public bool IsBatchTracked { get; private set; } = true;
    public int? ShelfLifeDays { get; private set; }
    public string? Description { get; private set; }

    /// <summary>LR (D5): lent per unit, never distributed. Changed only through <see cref="SetLendable"/>.</summary>
    public bool IsLendable { get; private set; }

    /// <summary>LR (D8): overrides <c>Lending.DefaultPeriodDays</c> for this product; null = the setting.</summary>
    public int? DefaultLoanDays { get; private set; }

    public static Result<Product> Create(
        string sku, string nameAr, Guid categoryId, Guid unitOfMeasureId,
        bool isBatchTracked, int? shelfLifeDays, string? description)
    {
        if (DomainErrors.Blank(sku))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new Product(sku, nameAr, categoryId, unitOfMeasureId, isBatchTracked, shelfLifeDays, description);
    }

    public Result Update(string nameAr, Guid categoryId, Guid unitOfMeasureId, int? shelfLifeDays, string? description)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;
        CategoryId = categoryId;
        UnitOfMeasureId = unitOfMeasureId;
        ShelfLifeDays = shelfLifeDays;
        Description = description;

        return Result.Success();
    }

    /// <summary>LR: the flag and the default loan days. The caller checks the stock/unit rules (D-L10) first.</summary>
    public Result SetLendable(bool isLendable, int? defaultLoanDays)
    {
        if (defaultLoanDays is < 1 or > 3650)
        {
            return DomainErrors.ValueOutOfRange;
        }

        IsLendable = isLendable;
        DefaultLoanDays = defaultLoanDays;
        return Result.Success();
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
