using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Items;

/// <summary>
/// INV3 (ERD §3): an item group. A tree of up to <see cref="MaxDepth"/> levels - the owner's CAT
/// decision (2026-11-11), which the ERD's "one level only" predates.
/// </summary>
internal sealed class ItemGroup : Entity, IAuditable
{
    public const int MaxDepth = 5;

    private ItemGroup()
    {
    }

    private ItemGroup(string code, string nameAr, Guid? parentId)
    {
        Code = code;
        NameAr = nameAr;
        ParentId = parentId;
    }

    /// <summary>J (D-6): server-generated <c>GRP-0001</c>, immutable.</summary>
    public string Code { get; private set; } = null!;

    public string NameAr { get; private set; } = null!;
    public Guid? ParentId { get; private set; }

    public static Result<ItemGroup> Create(string code, string nameAr, Guid? parentId)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        return DomainErrors.Blank(nameAr) ? DomainErrors.NameRequired : new ItemGroup(code, nameAr, parentId);
    }

    public Result Update(string nameAr, Guid? parentId)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;
        ParentId = parentId;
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
