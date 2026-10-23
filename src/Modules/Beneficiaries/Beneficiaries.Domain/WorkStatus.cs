using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>FAM-A1 (plan §2.3): a family member's work status («لا يعمل», «عمل حر», …), shown with the member's own
/// <c>Occupation</c> text. Managed like <see cref="SocialStatus"/>; deactivated, never deleted.</summary>
internal sealed class WorkStatus : Entity, IAuditable
{
    private WorkStatus()
    {
    }

    private WorkStatus(string nameAr) => NameAr = nameAr;

    public string NameAr { get; private set; } = null!;

    public static WorkStatus Create(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new WorkStatus(nameAr);
    }

    public void Update(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
