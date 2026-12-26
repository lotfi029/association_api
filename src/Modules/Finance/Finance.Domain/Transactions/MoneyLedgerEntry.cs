using Finance.Domain.Enums;
using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Transactions;

/// <summary>
/// Plan §1, table 7 - «سجل الحركات», table <c>fin.MoneyLedger</c>. One signed row per account per posting; the sum of
/// <see cref="Amount"/> per account equals <c>FinancialAccounts.Balance</c> (proved by
/// <c>scripts/kproof/sql/fin_balance_check.sql</c>). <b>Insert-only</b>: REVOKE + a row trigger + a statement-level
/// no-truncate trigger, exactly the <c>inv</c>/<c>kit</c> ledger shape. Staged only by <c>MoneyLedgerEngine</c>.
/// <para>
/// <see cref="TransactionId"/> is null only on an <see cref="LedgerEntryType.Opening"/> row (an opening balance has no
/// document; the audit trail and this row record it) - a CHECK enforces it. <see cref="FundId"/> is the document's
/// fund (a transfer: each side its own; an opening: its account's). It still equals the account's fund (D-FIN-9: that cannot
/// change once the account has ledger rows) - the approval refuses a document of another one.
/// </para>
/// </summary>
internal sealed class MoneyLedgerEntry
{
    private MoneyLedgerEntry()
    {
    }

    private MoneyLedgerEntry(
        Guid accountId, Guid fundId, Guid? transactionId, decimal amount, LedgerEntryType entryType, DateOnly date,
        Guid? categoryId, DateTime postedAtUtc, Guid postedBy)
    {
        Id = Guid.CreateVersion7();
        AccountId = accountId;
        FundId = fundId;
        TransactionId = transactionId;
        Amount = amount;
        EntryType = entryType;
        Date = date;
        CategoryId = categoryId;
        PostedAtUtc = postedAtUtc;
        PostedBy = postedBy;
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid FundId { get; private set; }
    public Guid? TransactionId { get; private set; }

    /// <summary>Signed: positive into the account, negative out of it. Never zero.</summary>
    public decimal Amount { get; private set; }

    public LedgerEntryType EntryType { get; private set; }
    public DateOnly Date { get; private set; }
    public Guid? CategoryId { get; private set; }
    public DateTime PostedAtUtc { get; private set; }
    public Guid PostedBy { get; private set; }

    public static Result<MoneyLedgerEntry> Record(
        Guid accountId, Guid fundId, Guid? transactionId, decimal amount, LedgerEntryType entryType, DateOnly date,
        Guid? categoryId, DateTime postedAtUtc, Guid postedBy)
    {
        if (accountId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (amount == 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (transactionId is null && entryType != LedgerEntryType.Opening)
        {
            return DomainErrors.IdRequired;
        }

        return new MoneyLedgerEntry(accountId, fundId, transactionId, amount, entryType, date, categoryId, postedAtUtc, postedBy);
    }
}
