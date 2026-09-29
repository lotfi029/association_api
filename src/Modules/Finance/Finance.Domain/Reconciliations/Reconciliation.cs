using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Reconciliations;

/// <summary>
/// Plan §1, table 11 - «التسويات والجرد». A cash count (<see cref="ReconciliationKind.CashCount"/>, counted per
/// denomination in <see cref="CashCountLine"/>) or a bank statement check (<see cref="ReconciliationKind.BankStatement"/>,
/// cleared ledger rows in <see cref="ReconciliationItem"/>) of one account as of <see cref="AsOfDate"/>.
/// <para>
/// Submit snapshots <see cref="SystemBalance"/> (the ledger sum on or before <see cref="AsOfDate"/>) and computes
/// <see cref="Difference"/>. Approve re-computes the snapshot under the account lock (O7: moved → 409, re-submit), posts a
/// non-zero difference as an Adjustment, and locks the period (D-FIN-18). At most one open (Draft or PendingApproval)
/// reconciliation per account - a partial unique index. <see cref="FundId"/> is a copy of the account's fund, for fund
/// scope.
/// </para>
/// </summary>
internal sealed class Reconciliation : Entity, IAuditable
{
    private Reconciliation()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid AccountId { get; private set; }
    public Guid FundId { get; private set; }
    public ReconciliationKind Kind { get; private set; }
    public DateOnly AsOfDate { get; private set; }
    public decimal? SystemBalance { get; private set; }
    public decimal? CountedBalance { get; private set; }
    public decimal? StatementBalance { get; private set; }
    public decimal OutstandingIn { get; private set; }
    public decimal OutstandingOut { get; private set; }
    public decimal? Difference { get; private set; }
    public string? Reason { get; private set; }
    public string? Notes { get; private set; }
    public ReconciliationStatus Status { get; private set; }
    public Guid? AdjustmentTransactionId { get; private set; }
    public Guid PreparedBy { get; private set; }
    public Guid? SubmittedBy { get; private set; }
    public DateTime? SubmittedAtUtc { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }
    public Guid? CancelledBy { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public string? CancelReason { get; private set; }

    public static Reconciliation Create(
        string number, Guid accountId, Guid fundId, ReconciliationKind kind, DateOnly asOfDate, string? notes, Guid preparedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        return new Reconciliation
        {
            Number = number,
            AccountId = accountId,
            FundId = fundId,
            Kind = kind,
            AsOfDate = asOfDate,
            Notes = notes,
            PreparedBy = preparedBy,
            Status = ReconciliationStatus.Draft,
        };
    }

    public void SetCountedBalance(decimal counted)
    {
        Expect(ReconciliationStatus.Draft);
        CountedBalance = counted;
    }

    public void SetStatementBalance(decimal statement)
    {
        Expect(ReconciliationStatus.Draft);
        StatementBalance = statement;
    }

    public void SetReason(string? reason)
    {
        Expect(ReconciliationStatus.Draft);
        Reason = reason;
    }

    /// <summary>Draft → PendingApproval with the snapshot. <paramref name="difference"/> is computed by the caller per
    /// kind (cash: counted − system; bank: statement − (system − outstanding in + outstanding out)).</summary>
    public void Submit(decimal systemBalance, decimal outstandingIn, decimal outstandingOut, decimal difference, Guid employeeId, DateTime nowUtc)
    {
        Expect(ReconciliationStatus.Draft);
        SystemBalance = systemBalance;
        OutstandingIn = outstandingIn;
        OutstandingOut = outstandingOut;
        Difference = difference;
        Status = ReconciliationStatus.PendingApproval;
        SubmittedBy = employeeId;
        SubmittedAtUtc = nowUtc;
    }

    /// <summary>O7: the snapshot moved since submit - back to Draft to be re-submitted.</summary>
    public void ReturnToDraft()
    {
        Expect(ReconciliationStatus.PendingApproval);
        Status = ReconciliationStatus.Draft;
    }

    public void Approve(Guid? adjustmentTransactionId, Guid employeeId, DateTime nowUtc)
    {
        Expect(ReconciliationStatus.PendingApproval);
        Status = ReconciliationStatus.Approved;
        AdjustmentTransactionId = adjustmentTransactionId;
        ApprovedBy = employeeId;
        ApprovedAtUtc = nowUtc;
    }

    public void Cancel(string? reason, Guid employeeId, DateTime nowUtc)
    {
        if (Status is not (ReconciliationStatus.Draft or ReconciliationStatus.PendingApproval))
        {
            throw new InvalidOperationException("Only an open reconciliation can be cancelled.");
        }

        Status = ReconciliationStatus.Cancelled;
        CancelReason = reason;
        CancelledBy = employeeId;
        CancelledAtUtc = nowUtc;
    }

    private void Expect(ReconciliationStatus status)
    {
        if (Status != status)
        {
            throw new InvalidOperationException($"Expected status {status}, found {Status}.");
        }
    }
}
