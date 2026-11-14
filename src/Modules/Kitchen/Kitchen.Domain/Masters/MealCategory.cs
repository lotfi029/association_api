using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Masters;

/// <summary>KV2 (BRD ME-2): a meal category lookup.</summary>
internal sealed class MealCategory : Entity, IAuditable
{
    private MealCategory()
    {
    }

    public string NameAr { get; private set; } = null!;

    public static Result<MealCategory> Create(string nameAr) =>
        DomainErrors.Blank(nameAr) ? DomainErrors.NameRequired : new MealCategory { NameAr = nameAr.Trim() };

    public Result Rename(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr.Trim();
        return Result.Success();
    }

    public void SetActiveFlag(bool active) => SetActive(active);
}
