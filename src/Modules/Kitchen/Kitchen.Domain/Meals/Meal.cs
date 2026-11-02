using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Meals;

/// <summary>Plan §1. A menu item together with its recipe header. <see cref="Code"/> is
/// server-generated (<c>MEAL_0001</c>, K3, via <c>DocumentNumbering</c>).</summary>
internal sealed class Meal : Entity, IAuditable
{
    private Meal()
    {
    }

    private Meal(string code, string nameAr, int yieldServings, int shelfLifeHours)
    {
        Code = code;
        NameAr = nameAr;
        YieldServings = yieldServings;
        ShelfLifeHours = shelfLifeHours;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public int YieldServings { get; private set; }
    public int ShelfLifeHours { get; private set; }

    /// <summary>KS-A2 (P1/D5): the meal's sponsor - a Suppliers-module supplier or donor record (any
    /// type, active when set). Copied onto each production order (overridable) and each meal batch.</summary>
    public Guid? SponsorSupplierId { get; private set; }

    public void SetSponsor(Guid? sponsorSupplierId) => SponsorSupplierId = sponsorSupplierId;

    public static Result<Meal> Create(string code, string nameAr, int yieldServings, int shelfLifeHours)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (yieldServings <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (shelfLifeHours <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new Meal(code, nameAr, yieldServings, shelfLifeHours);
    }

    public Result Update(string nameAr, int yieldServings, int shelfLifeHours)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (yieldServings <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (shelfLifeHours <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        NameAr = nameAr;
        YieldServings = yieldServings;
        ShelfLifeHours = shelfLifeHours;

        return Result.Success();
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
