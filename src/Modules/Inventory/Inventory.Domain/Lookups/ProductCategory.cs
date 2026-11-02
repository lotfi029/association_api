using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Lookups;

/// <summary>FR-CAT-001. One level of nesting - <see cref="ParentCategoryId"/> is a bare
/// <c>Guid?</c> self-reference with no navigation property (ADR-009's bootstrap shape, matching
/// Hr's own no-navigation convention for a same-schema FK nothing needs to traverse both
/// ways).</summary>
internal sealed class ProductCategory : Entity, IAuditable
{
    private ProductCategory()
    {
    }

    private ProductCategory(string nameAr, Guid? parentCategoryId)
    {
        NameAr = nameAr;
        ParentCategoryId = parentCategoryId;
    }

    public string NameAr { get; private set; } = null!;
    public Guid? ParentCategoryId { get; private set; }

    public static Result<ProductCategory> Create(string nameAr, Guid? parentCategoryId)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new ProductCategory(nameAr, parentCategoryId);
    }

    public Result Update(string nameAr, Guid? parentCategoryId)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;
        ParentCategoryId = parentCategoryId;

        return Result.Success();
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
