using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Masters;

/// <summary>
/// KV2 (BRD RC-1/RC-4): one recipe version of a meal (<c>RCP_</c>). Per Meal: the ingredient quantities are per serving
/// (batch size 1). Per Batch: per batch of <see cref="YieldServings"/>. A version used by a production line is frozen;
/// editing then means a new version. At most one version per meal is active (the one new lines take).
/// </summary>
internal sealed class RecipeVersion : Entity, IAuditable
{
    private RecipeVersion()
    {
    }

    public Guid MealId { get; private set; }
    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public int Version { get; private set; }
    public RecipeMode Mode { get; private set; }
    public int YieldServings { get; private set; }
    public bool IsFrozen { get; private set; }
    public DateTime? FrozenAtUtc { get; private set; }

    public static Result<RecipeVersion> Create(Guid mealId, string code, string nameAr, int version, RecipeMode mode, int yieldServings)
    {
        if (mealId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        RecipeVersion v = new() { MealId = mealId, Code = code, Version = version };
        Result set = v.Update(nameAr, mode, yieldServings);
        if (set.IsFailure)
        {
            return set.Error;
        }

        v.SetActive(false);
        return v;
    }

    public Result Update(string nameAr, RecipeMode mode, int yieldServings)
    {
        if (IsFrozen)
        {
            return RecipeErrors.Frozen;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (!Enum.IsDefined(mode))
        {
            return DomainErrors.ValueInvalid;
        }

        int yield = mode == RecipeMode.PerMeal ? 1 : yieldServings;
        if (yield <= 0)
        {
            return RecipeErrors.YieldRequired;
        }

        NameAr = nameAr.Trim();
        Mode = mode;
        YieldServings = yield;
        return Result.Success();
    }

    /// <summary>
    /// RC-3 (MCS, owner 2026-12-09): one ingredient's total for <paramref name="servings"/>, in the quantity's own unit - the
    /// recipe scaled by meals, never rounded up to whole batches: qty ÷ batch size × servings (Per Meal: batch size 1).
    /// Whole-unit items are rounded up by the caller (<c>RecipeScaling</c>), which knows the item's unit.
    /// </summary>
    public decimal Requirement(decimal qty, int servings) => qty * servings / YieldServings;

    /// <summary>RC-3: the per-serving figure shown next to every total.</summary>
    public decimal PerServing(decimal qty) => Mode == RecipeMode.PerMeal ? qty : qty / YieldServings;

    public void Freeze(DateTime nowUtc)
    {
        if (!IsFrozen)
        {
            IsFrozen = true;
            FrozenAtUtc = nowUtc;
        }
    }

    public void SetCurrent(bool current) => SetActive(current);
}
