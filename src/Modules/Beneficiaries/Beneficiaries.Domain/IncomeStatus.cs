using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>FAM-A1 (plan §2.3, O2): the family's income status («بلا دخل», «دخل محدود», …) - per family, not per member.
/// Managed like <see cref="SocialStatus"/>; deactivated, never deleted.</summary>
internal sealed class IncomeStatus : Entity, IAuditable
{
    private IncomeStatus()
    {
    }

    private IncomeStatus(string nameAr) => NameAr = nameAr;

    public string NameAr { get; private set; } = null!;

    public static IncomeStatus Create(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new IncomeStatus(nameAr);
    }

    public void Update(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
