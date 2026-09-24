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

    private KitchenSite(string nameAr, string? nameEn, string? location)
    {
        NameAr = nameAr;
        NameEn = nameEn;
        Location = location;
    }

    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
    public string? Location { get; private set; }

    public static KitchenSite Create(string nameAr, string? nameEn, string? location)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new KitchenSite(nameAr, nameEn, location);
    }

    public void Update(string nameAr, string? nameEn, string? location)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        NameEn = nameEn;
        Location = location;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
