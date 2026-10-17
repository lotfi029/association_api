using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>BS-A2 (change #7, default A1): a beneficiary's priority level - an admin-managed list (seeded «عالية 1 /
/// متوسطة 2 / منخفضة 3» by the migration), gated like case types (<c>Settings.View</c>/<c>Settings.Update</c>).
/// <see cref="Rank"/> is unique and orders lists (1 = most urgent). <see cref="ColorToken"/> is a design-token name the web
/// maps to a colour, never a hex value. Deactivate, never delete (BR-007). Arabic only - no English name column
/// (BS-A1b).</summary>
internal sealed class BeneficiaryPriority : Entity, IAuditable
{
    public const int MaxColorTokenLength = 32;

    private BeneficiaryPriority()
    {
    }

    private BeneficiaryPriority(string nameAr, int rank, string colorToken)
    {
        NameAr = nameAr;
        Rank = rank;
        ColorToken = colorToken;
    }

    public string NameAr { get; private set; } = null!;
    public int Rank { get; private set; }
    public string ColorToken { get; private set; } = null!;

    public static BeneficiaryPriority Create(string nameAr, int rank, string colorToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        ArgumentException.ThrowIfNullOrWhiteSpace(colorToken);
        return new BeneficiaryPriority(nameAr, rank, colorToken);
    }

    public void Update(string nameAr, int rank, string colorToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        ArgumentException.ThrowIfNullOrWhiteSpace(colorToken);
        NameAr = nameAr;
        Rank = rank;
        ColorToken = colorToken;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
