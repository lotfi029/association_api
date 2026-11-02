using Beneficiaries.Domain.Errors;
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

    public static Result<CaseType> Create(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new CaseType(nameAr);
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
