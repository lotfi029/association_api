using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain;

<<<<<<< Updated upstream
/// <summary>FAM-A1 (plan §2.3): a family member's health status («سليم», «مرض مزمن», «إعاقة», …). Health data is sensitive:
/// a member's value is read and written only with <c>Inventory.Families.Members.Health</c>. The lookup itself is
/// managed like <see cref="SocialStatus"/>; deactivated, never deleted.</summary>
=======
>>>>>>> Stashed changes
internal sealed class HealthStatus : Entity, IAuditable
{
    private HealthStatus()
    {
    }

    private HealthStatus(string nameAr) => NameAr = nameAr;

    public string NameAr { get; private set; } = null!;

    public static Result<HealthStatus> Create(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new HealthStatus(nameAr);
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
