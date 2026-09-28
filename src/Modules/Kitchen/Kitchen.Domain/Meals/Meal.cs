using SharedKernel;

namespace Kitchen.Domain.Meals;

/// <summary>Plan §1. A menu item together with its recipe header. <see cref="Code"/> is
/// server-generated (<c>MEAL_0001</c>, K3, via <c>DocumentNumbering</c>).</summary>
internal sealed class Meal : Entity, IAuditable
{
    private Meal()
    {
    }

    private Meal(string code, string nameAr, string? nameEn, int yieldServings, int shelfLifeHours)
    {
        Code = code;
        NameAr = nameAr;
        NameEn = nameEn;
        YieldServings = yieldServings;
        ShelfLifeHours = shelfLifeHours;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
    public int YieldServings { get; private set; }
    public int ShelfLifeHours { get; private set; }

    /// <summary>KS-A2 (P1/D5): the meal's sponsor - a Suppliers-module supplier or donor record (any
    /// type, active when set). Copied onto each production order (overridable) and each meal batch.</summary>
    public Guid? SponsorSupplierId { get; private set; }

    public void SetSponsor(Guid? sponsorSupplierId) => SponsorSupplierId = sponsorSupplierId;

    public static Meal Create(string code, string nameAr, string? nameEn, int yieldServings, int shelfLifeHours)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);

        if (yieldServings <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(yieldServings), "Yield servings must be positive.");
        }

        if (shelfLifeHours <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(shelfLifeHours), "Shelf life hours must be positive.");
        }

        return new Meal(code, nameAr, nameEn, yieldServings, shelfLifeHours);
    }

    public void Update(string nameAr, string? nameEn, int yieldServings, int shelfLifeHours)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);

        if (yieldServings <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(yieldServings), "Yield servings must be positive.");
        }

        if (shelfLifeHours <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(shelfLifeHours), "Shelf life hours must be positive.");
        }

        NameAr = nameAr;
        NameEn = nameEn;
        YieldServings = yieldServings;
        ShelfLifeHours = shelfLifeHours;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
