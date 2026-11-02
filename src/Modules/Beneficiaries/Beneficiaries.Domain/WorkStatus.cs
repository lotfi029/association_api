using Beneficiaries.Domain.Errors;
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

    public static Result<WorkStatus> Create(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new WorkStatus(nameAr);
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
