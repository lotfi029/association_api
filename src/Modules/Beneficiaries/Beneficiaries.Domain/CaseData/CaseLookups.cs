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

    protected void SetName(string nameAr, int sortOrder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr.Trim();
        SortOrder = sortOrder;
    }

    public void Update(string nameAr, int sortOrder) => SetName(nameAr, sortOrder);

    public void SetActiveState(bool isActive) => SetActive(isActive);
}

/// <summary>FC A2: «المحافظة». <see cref="Code"/> is the two-digit governorate code inside the Egyptian national id (F9).</summary>
internal sealed class Governorate : CaseLookup
{
    private Governorate()
    {
    }

    public string? Code { get; private set; }

    public static Governorate Create(string nameAr, int sortOrder, string? code)
    {
        var g = new Governorate { Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim() };
        g.SetName(nameAr, sortOrder);
        return g;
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

    public static Center Create(Guid governorateId, string nameAr, int sortOrder)
    {
        var c = new Center { GovernorateId = governorateId };
        c.SetName(nameAr, sortOrder);
        return c;
    }
}

/// <summary>FC A2: «القرية / الحي» under a centre.</summary>
internal sealed class Village : CaseLookup
{
    private Village()
    {
    }

    public Guid CenterId { get; private set; }

    public static Village Create(Guid centerId, string nameAr, int sortOrder)
    {
        var v = new Village { CenterId = centerId };
        v.SetName(nameAr, sortOrder);
        return v;
    }
}

/// <summary>FC A2: «نوع الدخل».</summary>
internal sealed class IncomeType : CaseLookup
{
    private IncomeType()
    {
    }

    public static IncomeType Create(string nameAr, int sortOrder)
    {
        var t = new IncomeType();
        t.SetName(nameAr, sortOrder);
        return t;
    }
}

/// <summary>FC A2: «نوع المصروف».</summary>
internal sealed class ExpenseType : CaseLookup
{
    private ExpenseType()
    {
    }

    public static ExpenseType Create(string nameAr, int sortOrder)
    {
        var t = new ExpenseType();
        t.SetName(nameAr, sortOrder);
        return t;
    }
}

/// <summary>FC A2 (used by A3's need documents): «نوع المستند».</summary>
internal sealed class DocumentType : CaseLookup
{
    private DocumentType()
    {
    }

    public static DocumentType Create(string nameAr, int sortOrder)
    {
        var t = new DocumentType();
        t.SetName(nameAr, sortOrder);
        return t;
    }
}
