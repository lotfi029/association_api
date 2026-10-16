using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>FR-BEN-001-adjacent lookup, gated behind <c>Settings.View</c>/<c>Settings.Update</c>
/// like HR's job titles and contract types - no dedicated permission group.</summary>
internal sealed class CaseType : Entity, IAuditable
{
    private CaseType()
    {
    }

    private CaseType(string nameAr) => NameAr = nameAr;

    public string NameAr { get; private set; } = null!;

    public static CaseType Create(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new CaseType(nameAr);
    }

    public void Update(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
