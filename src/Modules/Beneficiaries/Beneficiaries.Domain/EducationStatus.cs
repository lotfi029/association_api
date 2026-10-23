using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>FAM-A1 (plan §2.3): a family member's education status («ابتدائي», «جامعي», …), shown with the member's own
/// <c>EducationDetail</c> text. Managed like <see cref="SocialStatus"/> (<c>Settings.View</c>/<c>Settings.Update</c>);
/// deactivated, never deleted.</summary>
internal sealed class EducationStatus : Entity, IAuditable
{
    private EducationStatus()
    {
    }

    private EducationStatus(string nameAr) => NameAr = nameAr;

    public string NameAr { get; private set; } = null!;

    public static EducationStatus Create(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new EducationStatus(nameAr);
    }

    public void Update(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
