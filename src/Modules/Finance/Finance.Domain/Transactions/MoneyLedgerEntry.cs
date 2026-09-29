using Finance.Domain.Enums;

namespace Finance.Domain.Transactions;

/// <summary>
/// Plan §1, table 7 - «سجل الحركات», table <c>fin.MoneyLedger</c>. One signed row per account per posting; the sum of
/// <see cref="Amount"/> per account equals <c>FinancialAccounts.Balance</c> (proved by
/// <c>scripts/kproof/sql/fin_balance_check.sql</c>). <b>Insert-only</b>: REVOKE + a row trigger + a statement-level
/// no-truncate trigger, exactly the <c>inv</c>/<c>kit</c> ledger shape. Staged only by <c>MoneyLedgerEngine</c>.
/// <para>
/// <see cref="TransactionId"/> is null only on an <see cref="LedgerEntryType.Opening"/> row (an opening balance has no
/// document; the audit trail and this row record it) - a CHECK enforces it. <see cref="FundId"/> is the account's fund
/// at posting time (D-FIN-9 keeps them equal: an account's fund cannot change once it has ledger rows).
/// </para>
/// </summary>
internal sealed class MoneyLedgerEntry
{
    private MoneyLedgerEntry()
    {
    }

    private MoneyLedgerEntry(
        Guid accountId, Guid fundId, Guid? transactionId, decimal amount, LedgerEntryType entryType, DateOnly date,
        Guid? categoryId, Guid? kitchenId, DateTime postedAtUtc, Guid postedBy)
    {
        Id = Guid.CreateVersion7();
        AccountId = accountId;
        FundId = fundId;
        TransactionId = transactionId;
        Amount = amount;
        EntryType = entryType;
        Date = date;
        CategoryId = categoryId;
        KitchenId = kitchenId;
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
    public Guid? KitchenId { get; private set; }
    public DateTime PostedAtUtc { get; private set; }
    public Guid PostedBy { get; private set; }

    public static MoneyLedgerEntry Record(
        Guid accountId, Guid fundId, Guid? transactionId, decimal amount, LedgerEntryType entryType, DateOnly date,
        Guid? categoryId, Guid? kitchenId, DateTime postedAtUtc, Guid postedBy)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Account id is required.", nameof(accountId));
        }

        if (amount == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "A ledger row cannot move zero.");
        }

        if (transactionId is null && entryType != LedgerEntryType.Opening)
        {
            throw new ArgumentException("Only an Opening row has no document.", nameof(transactionId));
        }

        return new MoneyLedgerEntry(accountId, fundId, transactionId, amount, entryType, date, categoryId, kitchenId, postedAtUtc, postedBy);
    }
}
