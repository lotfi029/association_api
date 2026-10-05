using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Funds;

/// <summary>
/// Plan §1, table 1 - «الصناديق». D-FIN-7: two system funds (General «صندوق الخير العام», Kitchen «صندوق المطبخ»),
/// seeded by <c>FinanceSeeder</c>, <see cref="IsSystem"/> and never deactivated; every other fund is created with
/// <see cref="FundKind.Other"/> (e.g. a zakat fund). D-FIN-9: a fund's balance is the sum of its accounts' balances -
/// there is no balance column here.
/// </summary>
internal sealed class Fund : Entity, IAuditable
{
    private Fund()
    {
    }

    private Fund(string code, string nameAr, string? nameEn, FundKind kind, bool isSystem, string? notes)
    {
        Code = code;
        NameAr = nameAr;
        NameEn = nameEn;
        Kind = kind;
        IsSystem = isSystem;
        Notes = notes;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
    public FundKind Kind { get; private set; }
    public bool IsSystem { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>A user-created fund - always <see cref="FundKind.Other"/>, never a system fund.</summary>
    public static Fund Create(string code, string nameAr, string? nameEn, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new Fund(code, nameAr, nameEn, FundKind.Other, isSystem: false, notes);
    }

    /// <summary>Seeding only (<c>FinanceSeeder</c>): the General, Kitchen and (rev. 2) Loan system funds.</summary>
    public static Fund SeedSystem(FundKind kind, string code, string nameAr, string? nameEn)
    {
        if (kind == FundKind.Other)
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "Only the General, Kitchen and Loan funds are system funds.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new Fund(code, nameAr, nameEn, kind, isSystem: true, notes: null);
    }

    /// <summary>The code is immutable; names and notes can change on any fund, system ones included.</summary>
    public void Update(string nameAr, string? nameEn, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        NameEn = nameEn;
        Notes = notes;
    }

    /// <summary>The caller refuses a system fund first (409 <c>Finance.SystemFund</c>); this only guards the contract.</summary>
    public void Deactivate()
    {
        if (IsSystem)
        {
            throw new InvalidOperationException("A system fund cannot be deactivated.");
        }

        SetActive(false);
    }

    public void Activate() => SetActive(true);
}
