using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Kitchens;

/// <summary>
/// Plan §1. Named <c>KitchenSite</c>, not <c>Kitchen</c> - the module's own root namespace is
/// already <c>Kitchen.*</c>, and a type named <c>Kitchen</c> inside namespace <c>Kitchen.Domain</c>
/// would collide with the namespace segment itself at every unqualified use site. The table name
/// stays <c>Kitchens</c> (see <c>KitchenConfiguration</c>) - only the CLR type is renamed.
/// D-KIT-3: many kitchens, each with assigned staff (a keeper-of-warehouse analogue, K2).
/// </summary>
internal sealed class KitchenSite : Entity, IAuditable
{
    private KitchenSite()
    {
    }

    private KitchenSite(string nameAr, string? location)
    {
        NameAr = nameAr;
        Location = location;
    }

    public string NameAr { get; private set; } = null!;
    public string? Location { get; private set; }

    /// <summary>KV2 (BRD KC-5, R1): the kitchen's one store - a V3 warehouse with <c>KitchenId</c> and RequireReceiving.
    /// A bare id, checked through <c>IWarehouseDirectory</c> (G-7).</summary>
    public Guid? StoreWarehouseId { get; private set; }

    public void SetStore(Guid? warehouseId) => StoreWarehouseId = warehouseId;

    public static Result<KitchenSite> Create(string nameAr, string? location)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new KitchenSite(nameAr, location);
    }

    public Result Update(string nameAr, string? location)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;
        Location = location;

        return Result.Success();
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
