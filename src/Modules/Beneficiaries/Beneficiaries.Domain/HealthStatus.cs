using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>FAM-A1 (plan §2.3): a family member's health status («سليم», «مرض مزمن», «إعاقة», …). Health data is sensitive:
/// a member's value is read and written only with <c>Inventory.Beneficiaries.Members.Health</c>. The lookup itself is
/// managed like <see cref="SocialStatus"/>; deactivated, never deleted.</summary>
internal sealed class HealthStatus : Entity, IAuditable
{
    private HealthStatus()
    {
    }

    private HealthStatus(string nameAr) => NameAr = nameAr;

    public string NameAr { get; private set; } = null!;

    public static HealthStatus Create(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new HealthStatus(nameAr);
    }

    public void Update(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
