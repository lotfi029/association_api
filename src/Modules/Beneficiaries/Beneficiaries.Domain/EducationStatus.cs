using Beneficiaries.Domain.Errors;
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

    public static Result<EducationStatus> Create(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new EducationStatus(nameAr);
    }

    public Result Update(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;
        return Result.Success();
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
