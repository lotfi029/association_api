using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Accounts;

/// <summary>
/// Plan §1, table 3 - «الخزائن والحسابات البنكية». A cash box or a bank account; every account belongs to exactly one
/// fund (D-FIN-9, FR-03).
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

    public static FinancialAccount Create(
        string number, string nameAr, AccountType type, Guid fundId, string? bankName, string? bankBranch,
        string? accountNumber, string? iban, Guid? custodianEmployeeId, decimal openingBalance, DateOnly openingDate, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        if (fundId == Guid.Empty)
        {
            throw new ArgumentException("Fund id is required.", nameof(fundId));
        }

        if (openingBalance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(openingBalance), "An opening balance cannot be negative.");
        }

        return new FinancialAccount(
            number, nameAr, type, fundId, bankName, bankBranch, accountNumber, iban,
            type == AccountType.Cash ? custodianEmployeeId : null, openingBalance, openingDate, notes);
    }

    public void Update(
        string nameAr, string? bankName, string? bankBranch, string? accountNumber, string? iban, Guid? custodianEmployeeId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        BankName = bankName;
        BankBranch = bankBranch;
        AccountNumber = accountNumber;
        Iban = iban;
        CustodianEmployeeId = Type == AccountType.Cash ? custodianEmployeeId : null;
        Notes = notes;
    }

    /// <summary>D-FIN-9: allowed only while nothing references the account (the caller checks, 409).</summary>
    public void ChangeFund(Guid fundId)
    {
        if (fundId == Guid.Empty)
        {
            throw new ArgumentException("Fund id is required.", nameof(fundId));
        }

        FundId = fundId;
    }

    /// <summary>Records a changed declared opening balance; the caller posts the delta Opening row through the engine.</summary>
    public void SetOpening(decimal openingBalance, DateOnly openingDate)
    {
        if (openingBalance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(openingBalance), "An opening balance cannot be negative.");
        }

        OpeningBalance = openingBalance;
        OpeningDate = openingDate;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
