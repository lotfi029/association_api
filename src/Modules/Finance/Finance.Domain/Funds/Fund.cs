using Finance.Domain.Enums;
using Finance.Domain.Errors;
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

    /// <summary>SPN (sponsorship engine): the fund a sponsorship asked for, created by the inbox handler with the id the
    /// sponsorship already holds (so the engine can name it before the event is processed). Always <see cref="FundKind.Other"/>.</summary>
    public static Result<Fund> CreateWithId(Guid id, string code, string nameAr, string? notes)
    {
        if (id == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        Result<Fund> fund = Create(code, nameAr, notes);
        if (fund.IsFailure)
        {
            return fund;
        }

        return new Fund(id, code, nameAr, notes);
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

        return new Fund(code, nameAr, kind, isSystem: true, notes: null);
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

    /// <summary>The caller refuses a system fund first (409 <c>Finance.SystemFund</c>); this only guards the contract.</summary>
    public Result Deactivate()
    {
        if (IsSystem)
        {
            return FinanceErrors.SystemFund;
        }

        SetActive(false);

        return Result.Success();
    }

    public void Activate() => SetActive(true);
}
