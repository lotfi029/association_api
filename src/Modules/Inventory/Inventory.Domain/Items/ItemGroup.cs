using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Items;

/// <summary>
/// INV3 (ERD §3): an item group (was ProductCategory). A tree of up to <see cref="MaxDepth"/> levels - the owner's CAT
/// decision (2026-11-11), which the ERD's "one level only" predates.
/// </summary>
internal sealed class ItemGroup : Entity, IAuditable
{
    public const int MaxDepth = 5;

    private ItemGroup()
    {
    }

    private ItemGroup(string nameAr, Guid? parentId)
    {
        NameAr = nameAr;
        ParentId = parentId;
    }

    public string NameAr { get; private set; } = null!;
    public Guid? ParentId { get; private set; }

    public static Result<ItemGroup> Create(string nameAr, Guid? parentId) =>
        DomainErrors.Blank(nameAr) ? DomainErrors.NameRequired : new ItemGroup(nameAr, parentId);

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

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
