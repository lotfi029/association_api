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
        string sku, string nameAr, string? nameEn, Guid categoryId, Guid unitOfMeasureId,
        bool isBatchTracked, int? shelfLifeDays, string? description)
    {
        Sku = sku;
        NameAr = nameAr;
        NameEn = nameEn;
        CategoryId = categoryId;
        UnitOfMeasureId = unitOfMeasureId;
        IsBatchTracked = isBatchTracked;
        ShelfLifeDays = shelfLifeDays;
        Description = description;
    }

    public string Sku { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
    public Guid CategoryId { get; private set; }
    public Guid UnitOfMeasureId { get; private set; }
    public bool IsBatchTracked { get; private set; } = true;
    public int? ShelfLifeDays { get; private set; }
    public string? Description { get; private set; }

    public static Product Create(
        string sku, string nameAr, string? nameEn, Guid categoryId, Guid unitOfMeasureId,
        bool isBatchTracked, int? shelfLifeDays, string? description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sku);
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new Product(sku, nameAr, nameEn, categoryId, unitOfMeasureId, isBatchTracked, shelfLifeDays, description);
    }

    public void Update(string nameAr, string? nameEn, Guid categoryId, Guid unitOfMeasureId, int? shelfLifeDays, string? description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        NameEn = nameEn;
        CategoryId = categoryId;
        UnitOfMeasureId = unitOfMeasureId;
        ShelfLifeDays = shelfLifeDays;
        Description = description;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
