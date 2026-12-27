using Finance.Domain.Enums;
using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Funds;

/// <summary>
/// Plan §1, table 1 - «الصناديق». D-FIN-7: two system funds (General «صندوق الخير العام», Kitchen «صندوق المطبخ»),
/// seeded by <c>FinanceSeeder</c> and <see cref="IsSystem"/>; the general one never stops (<see cref="NeverStops"/>); every other fund is created with
/// <see cref="FundKind.Other"/> (e.g. a zakat fund). A fund's balance is the sum of its own movements - there is no balance
/// column here.
/// </summary>
internal sealed class Fund : Entity, IAuditable
{
    private Fund()
    {
    }

    private Fund(string code, string nameAr, FundKind kind, bool isSystem, string? notes)
    {
        Code = code;
        NameAr = nameAr;
        Kind = kind;
        IsSystem = isSystem;
        Notes = notes;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public FundKind Kind { get; private set; }
    public bool IsSystem { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>«يسمح بالسالب»: with a confirm, a posting may take the fund below zero. Off for every new fund.</summary>
    public bool AllowNegative { get; private set; }

    /// <summary>The module it serves; at most one ACTIVE fund serves each (<c>UX_Funds_ServesModule</c>).</summary>
    public FundModule? ServesModule { get; private set; }

    /// <summary>The fund this one is a pocket of: a sponsorship program's money, inside the fund that serves the sponsorships.</summary>
    public Guid? ParentFundId { get; private set; }

    /// <summary>A pocket never goes below zero, serves no module, has no access list of its own, and stops only when its program
    /// closes.</summary>
    public bool IsPocket => ParentFundId is not null;

    /// <summary>A user-created fund - always <see cref="FundKind.Other"/>, never a system fund.</summary>
    public static Result<Fund> Create(string code, string nameAr, string? notes)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new Fund(code, nameAr, FundKind.Other, isSystem: false, notes);
    }

    /// <summary>The pocket of a sponsorship program, with the id the program already holds (so the engine can name it before the
    /// event is processed). Always <see cref="FundKind.Other"/>.</summary>
    public static Result<Fund> CreatePocket(Guid id, string code, string nameAr, Guid parentFundId)
    {
        if (id == Guid.Empty || parentFundId == Guid.Empty || parentFundId == id)
        {
            return DomainErrors.IdRequired;
        }

        Result<Fund> fund = Create(code, nameAr, null);
        return fund.IsFailure ? fund : new Fund(id, code, nameAr, null) { ParentFundId = parentFundId };
    }

    private Fund(Guid id, string code, string nameAr, string? notes)
        : base(id)
    {
        Code = code;
        NameAr = nameAr;
        Kind = FundKind.Other;
        IsSystem = false;
        Notes = notes;
    }

    /// <summary>Seeding only (<c>FinanceSeeder</c>): the General, Kitchen and (rev. 2) Loan system funds.</summary>
    public static Result<Fund> SeedSystem(FundKind kind, string code, string nameAr)
    {
        if (kind == FundKind.Other)
        {
            return FinanceErrors.SystemFund;
        }

        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new Fund(code, nameAr, kind, isSystem: true, notes: null)
        {
            ServesModule = kind switch
            {
                FundKind.Kitchen => FundModule.Kitchen,
                FundKind.Loan => FundModule.Loans,
                _ => null,
            },
        };
    }

    /// <summary>The code is immutable; names and notes can change on any fund, system ones included.</summary>
    public Result Update(string nameAr, string? notes)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;
        Notes = notes;

        return Result.Success();
    }

    public void SetAllowNegative(bool allow) => AllowNegative = allow;

    /// <summary>The caller checked, under the modules' key, that no other active fund serves it.</summary>
    public void Serve(FundModule? module) => ServesModule = module;

    /// <summary>«صندوق الخير العام»: the one fund that never stops - a Draft with no account waits on it.</summary>
    public bool NeverStops => Kind == FundKind.General;

    /// <summary>The caller refuses the general fund first (409 <c>Finance.SystemFund</c>); this only guards the contract.</summary>
    public Result Deactivate()
    {
        if (NeverStops)
        {
            return FinanceErrors.SystemFund;
        }

        SetActive(false);

        return Result.Success();
    }

    public void Activate() => SetActive(true);
}
