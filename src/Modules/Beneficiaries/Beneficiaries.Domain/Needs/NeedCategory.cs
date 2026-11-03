using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.Needs;

/// <summary>FC A2 (schema v5 §4, H1): one node of the needs tree (≤ 3 levels). The rules (target, sensitivity, minimum age,
/// social-status filter) live on the root (Level 1) only - children inherit them (<c>CK_NeedCategories_RootRules</c>).
/// <see cref="IsSelectable"/> nodes are what a need line names. Deactivated, never deleted.</summary>
internal sealed class NeedCategory : Entity, IAuditable
{
    public const int NameMax = 100;
    public const int UnitMax = 30;
    public const int MaxLevel = 3;

    private NeedCategory()
    {
    }

    public Guid? ParentId { get; private set; }
    public string NameAr { get; private set; } = null!;
    public short Level { get; private set; }
    public NeedTarget? Target { get; private set; }
    public bool IsSensitive { get; private set; }
    public short? MinAge { get; private set; }

    /// <summary>A JSON array of the allowed <c>SocialStatus</c> ids (root only); null = any.</summary>
    public string? SocialStatusFilter { get; private set; }

    public bool IsSelectable { get; private set; }
    public string? DefaultUnit { get; private set; }
    public decimal? DefaultUnitCost { get; private set; }
    public int SortOrder { get; private set; }

    /// <summary>SPM (plan §5, D-8): a root whose lines are «بنود كفالة» (a monthly amount a sponsor can take). Root only
    /// (<c>CK_NeedCategories_Sponsorable</c>); the children inherit it. Not a locked rule - it can be turned on or off.</summary>
    public bool IsSponsorable { get; private set; }

    public Result SetSponsorable(bool value)
    {
        if (value && Level != 1)
        {
            return CaseDataErrors.CategoryRootRulesOnly;
        }

        IsSponsorable = value;
        return Result.Success();
    }

    public static Result<NeedCategory> CreateRoot(
        string nameAr, NeedTarget target, bool isSensitive, short? minAge, string? socialStatusFilter, bool isSelectable,
        string? defaultUnit, decimal? defaultUnitCost, int sortOrder)
    {
        var c = new NeedCategory { Level = 1 };
        Result set = c.UpdateRoot(nameAr, target, isSensitive, minAge, socialStatusFilter, isSelectable, defaultUnit, defaultUnitCost, sortOrder);
        return set.IsFailure ? set.Error : c;
    }

    public static Result<NeedCategory> CreateChild(
        NeedCategory parent, string nameAr, bool isSelectable, string? defaultUnit, decimal? defaultUnitCost, int sortOrder)
    {
        if (parent.Level >= MaxLevel)
        {
            return CaseDataErrors.CategoryTooDeep;
        }

        var c = new NeedCategory { ParentId = parent.Id, Level = (short)(parent.Level + 1) };
        Result set = c.UpdateNode(nameAr, isSelectable, defaultUnit, defaultUnitCost, sortOrder);
        return set.IsFailure ? set.Error : c;
    }

    public Result UpdateRoot(
        string nameAr, NeedTarget target, bool isSensitive, short? minAge, string? socialStatusFilter, bool isSelectable,
        string? defaultUnit, decimal? defaultUnitCost, int sortOrder)
    {
        Result node = UpdateNode(nameAr, isSelectable, defaultUnit, defaultUnitCost, sortOrder);
        if (node.IsFailure)
        {
            return node;
        }

        Target = target;
        IsSensitive = isSensitive;
        MinAge = minAge;
        SocialStatusFilter = string.IsNullOrWhiteSpace(socialStatusFilter) ? null : socialStatusFilter;
        return Result.Success();
    }

    public Result UpdateNode(string nameAr, bool isSelectable, string? defaultUnit, decimal? defaultUnitCost, int sortOrder)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (defaultUnitCost is < 0)
        {
            return DomainErrors.CategoryCostNegative;
        }

        NameAr = nameAr.Trim();
        IsSelectable = isSelectable;
        DefaultUnit = string.IsNullOrWhiteSpace(defaultUnit) ? null : defaultUnit.Trim();
        DefaultUnitCost = defaultUnitCost;
        SortOrder = sortOrder;
        Touch();
        return Result.Success();
    }

    public void SetActiveState(bool isActive) => SetActive(isActive);
}
