using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.CaseData;

/// <summary>FC A2 (schema v5 §2): the shape every new case-study lookup shares - an Arabic name, a sort order, an active flag.
/// Deactivated, never deleted. Not mapped itself: each derived type is its own table.</summary>
internal abstract class CaseLookup : Entity, IAuditable
{
    public const int NameMax = 100;

    protected CaseLookup()
    {
    }

    /// <summary>F9: the seeded rows carry fixed ids, so a re-run of the migration finds them again.</summary>
    protected CaseLookup(Guid id)
        : base(id)
    {
    }

    public string NameAr { get; private set; } = null!;
    public int SortOrder { get; private set; }

    protected Result SetName(string nameAr, int sortOrder)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr.Trim();
        SortOrder = sortOrder;
        return Result.Success();
    }

    public Result Update(string nameAr, int sortOrder) => SetName(nameAr, sortOrder);

    public void SetActiveState(bool isActive) => SetActive(isActive);
}

/// <summary>FC A2: «المحافظة». <see cref="Code"/> is the two-digit governorate code inside the Egyptian national id (F9).</summary>
internal sealed class Governorate : CaseLookup
{
    private Governorate()
    {
    }

    public string? Code { get; private set; }

    public static Result<Governorate> Create(string nameAr, int sortOrder, string? code)
    {
        var g = new Governorate { Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim() };
        Result named = g.SetName(nameAr, sortOrder);
        return named.IsFailure ? named.Error : g;
    }

    public void SetCode(string? code) => Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim();
}

/// <summary>FC A2: «المركز» under a governorate.</summary>
internal sealed class Center : CaseLookup
{
    private Center()
    {
    }

    public Guid GovernorateId { get; private set; }

    public static Result<Center> Create(Guid governorateId, string nameAr, int sortOrder)
    {
        var c = new Center { GovernorateId = governorateId };
        Result named = c.SetName(nameAr, sortOrder);
        return named.IsFailure ? named.Error : c;
    }
}

/// <summary>FC A2: «القرية / الحي» under a centre.</summary>
internal sealed class Village : CaseLookup
{
    private Village()
    {
    }

    public Guid CenterId { get; private set; }

    public static Result<Village> Create(Guid centerId, string nameAr, int sortOrder)
    {
        var v = new Village { CenterId = centerId };
        Result named = v.SetName(nameAr, sortOrder);
        return named.IsFailure ? named.Error : v;
    }
}

/// <summary>FC A2: «نوع الدخل».</summary>
internal sealed class IncomeType : CaseLookup
{
    private IncomeType()
    {
    }

    public static Result<IncomeType> Create(string nameAr, int sortOrder)
    {
        var t = new IncomeType();
        Result named = t.SetName(nameAr, sortOrder);
        return named.IsFailure ? named.Error : t;
    }
}

/// <summary>FC A2: «نوع المصروف».</summary>
internal sealed class ExpenseType : CaseLookup
{
    private ExpenseType()
    {
    }

    /// <summary>«التصنيف المعتاد»: the need category suggested when an expense of this type becomes a need; null = none.
    /// A suggestion only: the need's own rules are checked when it is made.</summary>
    public Guid? NeedCategoryId { get; private set; }

    public void SuggestCategory(Guid? needCategoryId) => NeedCategoryId = needCategoryId;

    public static Result<ExpenseType> Create(string nameAr, int sortOrder)
    {
        var t = new ExpenseType();
        Result named = t.SetName(nameAr, sortOrder);
        return named.IsFailure ? named.Error : t;
    }
}

/// <summary>FC A2 (used by A3's need documents): «نوع المستند».</summary>
internal sealed class DocumentType : CaseLookup
{
    private DocumentType()
    {
    }

    public static Result<DocumentType> Create(string nameAr, int sortOrder)
    {
        var t = new DocumentType();
        Result named = t.SetName(nameAr, sortOrder);
        return named.IsFailure ? named.Error : t;
    }
}
