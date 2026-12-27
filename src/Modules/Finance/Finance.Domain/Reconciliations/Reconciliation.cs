using Finance.Domain.Enums;
using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Reconciliations;

/// <summary>
/// Plan §1, table 11 - «الجرد والمطابقة». A cash count (<see cref="ReconciliationKind.CashCount"/>, counted per
/// denomination in <see cref="CashCountLine"/>) or a bank statement check (<see cref="ReconciliationKind.BankStatement"/>,
/// cleared ledger rows in <see cref="ReconciliationItem"/>) of one account as of <see cref="AsOfDate"/>.
/// <para>
/// Submit snapshots <see cref="SystemBalance"/> (the ledger sum on or before <see cref="AsOfDate"/>) and computes
/// <see cref="Difference"/>. Approve re-computes the snapshot under the account lock (O7: moved → 409, re-submit), posts a
/// non-zero difference as an Adjustment, and locks the period (D-FIN-18). At most one open (Draft or PendingApproval)
/// reconciliation per account - a partial unique index. <see cref="FundId"/> takes a difference unless another is
/// picked: the general fund.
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

    public static Result<Reconciliation> Create(
        string number, Guid accountId, Guid fundId, ReconciliationKind kind, DateOnly asOfDate, string? notes, Guid preparedBy)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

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

    public Result SetCountedBalance(decimal counted)
    {
        Result expectResult6 = Expect(ReconciliationStatus.Draft);
        if (expectResult6.IsFailure)
        {
            return expectResult6.Error;
        }

        CountedBalance = counted;

        return Result.Success();
    }

    public Result SetStatementBalance(decimal statement)
    {
        Result expectResult5 = Expect(ReconciliationStatus.Draft);
        if (expectResult5.IsFailure)
        {
            return expectResult5.Error;
        }

        StatementBalance = statement;

        return Result.Success();
    }

    public Result SetReason(string? reason)
    {
        Result expectResult4 = Expect(ReconciliationStatus.Draft);
        if (expectResult4.IsFailure)
        {
            return expectResult4.Error;
        }

        Reason = reason;

        return Result.Success();
    }

    /// <summary>Draft → PendingApproval with the snapshot. <paramref name="difference"/> is computed by the caller per
    /// kind (cash: counted − system; bank: statement − (system − outstanding in + outstanding out)).</summary>
    public Result Submit(decimal systemBalance, decimal outstandingIn, decimal outstandingOut, decimal difference, Guid employeeId, DateTime nowUtc)
    {
        Result expectResult3 = Expect(ReconciliationStatus.Draft);
        if (expectResult3.IsFailure)
        {
            return expectResult3.Error;
        }

        SystemBalance = systemBalance;
        OutstandingIn = outstandingIn;
        OutstandingOut = outstandingOut;
        Difference = difference;
        Status = ReconciliationStatus.PendingApproval;
        SubmittedBy = employeeId;
        SubmittedAtUtc = nowUtc;

        return Result.Success();
    }

    /// <summary>O7: the snapshot moved since submit - back to Draft to be re-submitted.</summary>
    public Result ReturnToDraft()
    {
        Result expectResult2 = Expect(ReconciliationStatus.PendingApproval);
        if (expectResult2.IsFailure)
        {
            return expectResult2.Error;
        }

        Status = ReconciliationStatus.Draft;

        return Result.Success();
    }

    public Result Approve(Guid? adjustmentTransactionId, Guid employeeId, DateTime nowUtc)
    {
        Result expectResult = Expect(ReconciliationStatus.PendingApproval);
        if (expectResult.IsFailure)
        {
            return expectResult.Error;
        }

        Status = ReconciliationStatus.Approved;
        AdjustmentTransactionId = adjustmentTransactionId;
        ApprovedBy = employeeId;
        ApprovedAtUtc = nowUtc;

        return Result.Success();
    }

    public Result Cancel(string? reason, Guid employeeId, DateTime nowUtc)
    {
        if (Status is not (ReconciliationStatus.Draft or ReconciliationStatus.PendingApproval))
        {
            return ReconciliationErrors.InvalidTransition;
        }

        Status = ReconciliationStatus.Cancelled;
        CancelReason = reason;
        CancelledBy = employeeId;
        CancelledAtUtc = nowUtc;

        return Result.Success();
    }

    private Result Expect(ReconciliationStatus status)
    {
        if (Status != status)
        {
            return ReconciliationErrors.InvalidTransition;
        }

        return Result.Success();
    }
}
