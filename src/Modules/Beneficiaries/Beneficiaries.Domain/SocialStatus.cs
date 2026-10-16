using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>FR-BEN-001-adjacent lookup, gated behind <c>Settings.View</c>/<c>Settings.Update</c>
/// like HR's job titles and contract types - no dedicated permission group (§1's 65-permission
/// count already accounts for this).</summary>
internal sealed class SocialStatus : Entity, IAuditable
{
    private SocialStatus()
    {
    }

    private SocialStatus(string nameAr) => NameAr = nameAr;

    public string NameAr { get; private set; } = null!;

    public static SocialStatus Create(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new SocialStatus(nameAr);
    }

    public void Update(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
