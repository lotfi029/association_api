using Finance.Domain.Enums;
using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Accounts;

/// <summary>
/// Plan §1, table 3 - «الخزائن والحسابات البنكية». A cash box or a bank account. It carries the money of any
/// fund (association_docs#216): <see cref="FundId"/> only says whose its starting balance was, and decides nothing else.
/// <para>
/// <see cref="Balance"/> is a cache of the sum of <c>MoneyLedger</c> rows for this account, written <b>only</b> by
/// <c>MoneyLedgerEngine</c> through a conditional raw <c>UPDATE</c> (D-FIN-10: <c>CHECK (Balance &gt;= 0)</c>, no
/// overdraft). EF never writes it after the insert (<c>SetAfterSaveBehavior(Ignore)</c>). Because that raw update moves
/// the row's <c>xmin</c>, a handler never modifies a tracked <see cref="FinancialAccount"/> after it has called the
/// engine (R6).
/// </para>
/// <para>
/// <see cref="OpeningBalance"/>/<see cref="OpeningDate"/> record what was declared; the money itself is the Opening
/// ledger row the engine posts.
/// </para>
/// </summary>
internal sealed class FinancialAccount : Entity, IAuditable
{
    private FinancialAccount()
    {
    }

    private FinancialAccount(
        string number, string nameAr, AccountType type, Guid fundId, string? bankName, string? bankBranch,
        string? accountNumber, string? iban, Guid? custodianEmployeeId, decimal openingBalance, DateOnly openingDate, string? notes)
    {
        Number = number;
        NameAr = nameAr;
        Type = type;
        FundId = fundId;
        BankName = bankName;
        BankBranch = bankBranch;
        AccountNumber = accountNumber;
        Iban = iban;
        CustodianEmployeeId = custodianEmployeeId;
        OpeningBalance = openingBalance;
        OpeningDate = openingDate;
        Notes = notes;
    }

    public string Number { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public AccountType Type { get; private set; }

    /// <summary>The fund the starting balance was declared for, kept as history. An account holds money of any fund: whose money is in
    /// it is the ledger's answer, never this column's.</summary>
    public Guid FundId { get; private set; }
    public string? BankName { get; private set; }
    public string? BankBranch { get; private set; }
    public string? AccountNumber { get; private set; }
    public string? Iban { get; private set; }

    /// <summary>The employee holding a cash box (cash accounts only) - a bare Guid into Hr.</summary>
    public Guid? CustodianEmployeeId { get; private set; }

    public decimal OpeningBalance { get; private set; }
    public DateOnly OpeningDate { get; private set; }

    /// <summary>The cached ledger sum - see the class comment. Starts at 0; only the engine changes it.</summary>
    public decimal Balance { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>«الخزينة الرئيسية»: the cash box payments and collections start on, at most one in the association (a unique index).</summary>
    public bool IsMain { get; private set; }

    public static Result<FinancialAccount> Create(
        string number, string nameAr, AccountType type, Guid fundId, string? bankName, string? bankBranch,
        string? accountNumber, string? iban, Guid? custodianEmployeeId, decimal openingBalance, DateOnly openingDate, string? notes)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (fundId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (openingBalance < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new FinancialAccount(
            number, nameAr, type, fundId, bankName, bankBranch, accountNumber, iban,
            type == AccountType.Cash ? custodianEmployeeId : null, openingBalance, openingDate, notes);
    }

    public Result Update(
        string nameAr, string? bankName, string? bankBranch, string? accountNumber, string? iban, Guid? custodianEmployeeId, string? notes)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;
        BankName = bankName;
        BankBranch = bankBranch;
        AccountNumber = accountNumber;
        Iban = iban;
        CustodianEmployeeId = Type == AccountType.Cash ? custodianEmployeeId : null;
        Notes = notes;

        return Result.Success();
    }

    /// <summary>Whose money the starting balance is; allowed only while the account has no movement (the caller checks, 409).</summary>
    public Result ChangeFund(Guid fundId)
    {
        if (fundId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        FundId = fundId;

        return Result.Success();
    }

    /// <summary>Records a changed declared opening balance; the caller posts the delta Opening row through the engine.</summary>
    public Result SetOpening(decimal openingBalance, DateOnly openingDate)
    {
        if (openingBalance < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        OpeningBalance = openingBalance;
        OpeningDate = openingDate;

        return Result.Success();
    }

    public Result MarkMain()
    {
        if (Type != AccountType.Cash || !IsActive)
        {
            return FinanceErrors.MainBoxCashOnly;
        }

        IsMain = true;

        return Result.Success();
    }

    public void UnmarkMain() => IsMain = false;

    public void Deactivate()
    {
        SetActive(false);
        IsMain = false;
    }

    public void Activate() => SetActive(true);
}
