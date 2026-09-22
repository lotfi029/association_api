using SharedKernel;

namespace Inventory.Domain.Lookups;

/// <summary>FR-BEN-001-adjacent lookup, gated behind <c>Settings.View</c>/<c>Settings.Update</c>
/// like HR's job titles and contract types - no dedicated permission group.</summary>
internal sealed class CaseType : Entity, IAuditable
{
    private CaseType()
    {
    }

    private CaseType(string nameAr, string? nameEn)
    {
        NameAr = nameAr;
        NameEn = nameEn;
    }

    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }

    public static CaseType Create(string nameAr, string? nameEn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new CaseType(nameAr, nameEn);
    }

    public void Update(string nameAr, string? nameEn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        NameEn = nameEn;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
