using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Loans;

/// <summary>
/// Rev. 2 table 6 - «القروض». One interest-free loan of a <see cref="Borrower"/>. The product's terms are COPIED here at
/// registration (SR-5.5), so changing or deactivating a product never changes an existing loan.
/// <para>
/// Money: the borrower receives <see cref="Amount"/> (the payout Expense) and repays <see cref="NetDue"/>; the
/// <see cref="DiscountAmount"/> is a grant of the loan fund, never collected and never written off (D-R2-1).
/// <see cref="CollectedAmount"/> is maintained only by a collection's approval and reversal (the sum of the live
/// <see cref="LoanAllocation"/> rows - <c>fin_loan_check.sql</c>); <see cref="WrittenOffAmount"/> only by an approved E5
/// write-off entry. Database CHECKs keep <c>CollectedAmount + WrittenOffAmount ≤ NetDue</c>.
/// </para>
/// <para>Only the lifecycle <see cref="Status"/> is stored; the sheet columns and statuses are computed on read by
/// <see cref="LoanMath"/> (D-R2-11).</para>
/// </summary>
internal sealed class Loan : Entity, IAuditable
{
    private Loan()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid BorrowerId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid ProjectId { get; private set; }
    public Guid FundId { get; private set; }

    public DateOnly RegistrationDate { get; private set; }
    public DateOnly? ExecutionDateOverride { get; private set; }
    public DateOnly ExecutionDate { get; private set; }

    public decimal Amount { get; private set; }
    public decimal DiscountRate { get; private set; }
    public decimal DiscountAmount { get; private set; }
    public decimal NetDue { get; private set; }
    public int InstallmentCount { get; private set; }
    public decimal InstallmentAmount { get; private set; }
    public decimal LastInstallmentAmount { get; private set; }

    public decimal CollectedAmount { get; private set; }
    public decimal WrittenOffAmount { get; private set; }

    public string? GuarantorName { get; private set; }
    public string? GuarantorNationalId { get; private set; }
    public string? GuarantorPhone { get; private set; }

    public LoanStatus Status { get; private set; }
    public bool IsConcurrent { get; private set; }
    public Guid? ConcurrentApprovedBy { get; private set; }
    public DateTime? ConcurrentApprovedAtUtc { get; private set; }
    public Guid? PayoutTransactionId { get; private set; }
    public string? CancelReason { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedBy { get; private set; }

    /// <summary>R2-FIX-1 (I-1): a loan that existed before go-live, entered once with what was collected so far. It has no
    /// payout document; its schedule and its opening allocations (no document) are laid at entry. <see cref="OpeningAsOfDate"/>
    /// is the date the collected-so-far figure is true at - the as-of reads count the loan from that date (CHECK: set exactly
    /// when <see cref="IsOpeningBalance"/>).</summary>
    public bool IsOpeningBalance { get; private set; }

    public DateOnly? OpeningAsOfDate { get; private set; }

    /// <summary>T of the sheet: what the borrower still owes (never negative).</summary>
    public decimal Remaining => Math.Max(0m, NetDue - CollectedAmount - WrittenOffAmount);

    /// <summary>Registration (§3.1). A loan for a borrower who already holds an Active or PayoutPending loan is
    /// <paramref name="isConcurrent"/> and waits in AwaitingApproval (D-R2-6); otherwise it starts as a Draft.</summary>
    public static Loan Register(
        string number, Guid borrowerId, LoanProduct product, Guid projectId, Guid fundId, DateOnly registrationDate,
        DateOnly? executionDateOverride, DateOnly executionDate, string? guarantorName, string? guarantorNationalId,
        string? guarantorPhone, string? notes, bool isConcurrent, Guid createdBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        var loan = new Loan
        {
            Number = number,
            BorrowerId = borrowerId,
            ProductId = product.Id,
            FundId = fundId,
            Amount = product.Amount,
            DiscountRate = product.DiscountRate,
            DiscountAmount = product.Amount - product.NetDue,
            NetDue = product.NetDue,
            InstallmentCount = product.Months,
            InstallmentAmount = product.Installment,
            LastInstallmentAmount = product.LastInstallment,
            IsConcurrent = isConcurrent,
            Status = isConcurrent ? LoanStatus.AwaitingApproval : LoanStatus.Draft,
            CreatedBy = createdBy,
        };
        loan.Update(projectId, registrationDate, executionDateOverride, executionDate, guarantorName, guarantorNationalId, guarantorPhone, notes);
        return loan;
    }

    /// <summary>Draft or AwaitingApproval only (the caller checks, 409 <c>Loan.InvalidTransition</c>). The product never
    /// changes: cancel and re-register.</summary>
    public void Update(
        Guid projectId, DateOnly registrationDate, DateOnly? executionDateOverride, DateOnly executionDate,
        string? guarantorName, string? guarantorNationalId, string? guarantorPhone, string? notes)
    {
        if (guarantorNationalId is not null && !LoanMath.IsNationalId(guarantorNationalId))
        {
            throw new ArgumentException("A national ID is exactly 14 digits.", nameof(guarantorNationalId));
        }

        ProjectId = projectId;
        RegistrationDate = registrationDate;
        ExecutionDateOverride = executionDateOverride;
        ExecutionDate = executionDate;
        GuarantorName = guarantorName;
        GuarantorNationalId = guarantorNationalId;
        GuarantorPhone = guarantorPhone;
        Notes = notes;
    }

    public bool IsEditable => Status is LoanStatus.Draft or LoanStatus.AwaitingApproval;

    /// <summary>R2-FIX-1 (I-1): an existing loan entered at go-live - Active at once (AwaitingApproval when concurrent,
    /// D-R2-6), with <paramref name="collectedToDate"/> already collected (0 ≤ collected &lt; NetDue: an ended loan is not
    /// entered). The caller lays the schedule and the opening allocations (<c>LoanLedger.LayOpening</c>).</summary>
    public static Loan RegisterOpening(
        string number, Guid borrowerId, LoanProduct product, Guid projectId, Guid fundId, DateOnly registrationDate,
        DateOnly? executionDateOverride, DateOnly executionDate, string? guarantorName, string? guarantorNationalId,
        string? guarantorPhone, string? notes, bool isConcurrent, decimal collectedToDate, DateOnly asOfDate, Guid createdBy)
    {
        Loan loan = Register(
            number, borrowerId, product, projectId, fundId, registrationDate, executionDateOverride, executionDate, guarantorName,
            guarantorNationalId, guarantorPhone, notes, isConcurrent, createdBy);
        loan.IsOpeningBalance = true;
        loan.Status = isConcurrent ? LoanStatus.AwaitingApproval : LoanStatus.Active;
        loan.SetOpening(collectedToDate, asOfDate);
        return loan;
    }

    /// <summary>The opening figures of an opening loan (entry, or an edit before any document collection).</summary>
    public void SetOpening(decimal collectedToDate, DateOnly asOfDate)
    {
        if (!IsOpeningBalance || Status is not (LoanStatus.Active or LoanStatus.AwaitingApproval))
        {
            throw new InvalidOperationException("Only an Active or AwaitingApproval opening loan has opening figures.");
        }

        if (collectedToDate < 0 || collectedToDate >= NetDue)
        {
            throw new ArgumentOutOfRangeException(nameof(collectedToDate), "The collected-so-far is between 0 and the net due (excluded).");
        }

        CollectedAmount = collectedToDate;
        OpeningAsOfDate = asOfDate;
    }

    /// <summary>D-R2-6: a concurrent loan approved by a manager - AwaitingApproval → Draft (an opening loan, which has no
    /// payout step, → Active).</summary>
    public void ApproveConcurrent(Guid approverId, DateTime nowUtc)
    {
        Expect(LoanStatus.AwaitingApproval);
        ConcurrentApprovedBy = approverId;
        ConcurrentApprovedAtUtc = nowUtc;
        Status = IsOpeningBalance ? LoanStatus.Active : LoanStatus.Draft;
    }

    /// <summary>R2-FIX-1 (I-1, B1): an opening loan with no document collection is cancelled (or, AwaitingApproval,
    /// rejected) - its schedule and opening allocations are removed by the caller, nothing is collected any more.</summary>
    public void CancelOpening(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (!IsOpeningBalance || Status is not (LoanStatus.Active or LoanStatus.AwaitingApproval))
        {
            throw new InvalidOperationException("Only an Active or AwaitingApproval opening loan can be cancelled this way.");
        }

        CollectedAmount = 0;
        Status = LoanStatus.Cancelled;
        CancelReason = reason;
    }

    /// <summary>The payout Expense was created: Draft → PayoutPending.</summary>
    public void RequestPayout(Guid transactionId)
    {
        Expect(LoanStatus.Draft);
        PayoutTransactionId = transactionId;
        Status = LoanStatus.PayoutPending;
    }

    /// <summary>The payout was approved: PayoutPending → Active (the schedule is generated alongside).</summary>
    public void PayoutApproved()
    {
        Expect(LoanStatus.PayoutPending);
        Status = LoanStatus.Active;
    }

    /// <summary>The payout document was rejected or cancelled: back to Draft, so it can be paid out again.</summary>
    public void PayoutReturned()
    {
        Expect(LoanStatus.PayoutPending);
        PayoutTransactionId = null;
        Status = LoanStatus.Draft;
    }

    /// <summary>The payout was reversed (approved) with no live collection: the loan is Cancelled.</summary>
    public void PayoutReversed(string reason)
    {
        if (Status is not (LoanStatus.Active or LoanStatus.Paid) || CollectedAmount != 0)
        {
            throw new InvalidOperationException("Only a paid-out loan with no collection can have its payout reversed.");
        }

        Status = LoanStatus.Cancelled;
        CancelReason = reason;
    }

    /// <summary>D-R2-5: cancel before payout (Draft, AwaitingApproval, PayoutPending).</summary>
    public void Cancel(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (Status is not (LoanStatus.Draft or LoanStatus.AwaitingApproval or LoanStatus.PayoutPending))
        {
            throw new InvalidOperationException("Only a loan not yet paid out can be cancelled.");
        }

        Status = LoanStatus.Cancelled;
        CancelReason = reason;
    }

    /// <summary>A collection was approved: T = 0 → Paid.</summary>
    public void AddCollected(decimal amount)
    {
        if (Status != LoanStatus.Active || amount <= 0 || amount > Remaining)
        {
            throw new InvalidOperationException("A collection is positive, not above the remaining balance, on an Active loan.");
        }

        CollectedAmount += amount;
        if (Remaining == 0)
        {
            Status = LoanStatus.Paid;
        }
    }

    /// <summary>A collection was reversed: Paid → Active.</summary>
    public void RemoveCollected(decimal amount)
    {
        if (Status is not (LoanStatus.Active or LoanStatus.Paid) || amount <= 0 || amount > CollectedAmount)
        {
            throw new InvalidOperationException("Only a collection of an Active or Paid loan can be reversed.");
        }

        CollectedAmount -= amount;
        if (Remaining > 0)
        {
            Status = LoanStatus.Active;
        }
    }

    /// <summary>An approved E5 write-off entry: the remaining balance is forgiven (D-R2-3).</summary>
    public void WriteOff(decimal amount)
    {
        if (Status != LoanStatus.Active || amount <= 0 || amount != Remaining)
        {
            throw new InvalidOperationException("A write-off forgives exactly the remaining balance of an Active loan.");
        }

        WrittenOffAmount = amount;
        Status = LoanStatus.WrittenOff;
    }

    /// <summary>The write-off entry was reversed: Active again (or Paid when nothing remains).</summary>
    public void UndoWriteOff()
    {
        if (Status != LoanStatus.WrittenOff)
        {
            throw new InvalidOperationException("Only a written-off loan can have its write-off reversed.");
        }

        WrittenOffAmount = 0;
        Status = Remaining == 0 ? LoanStatus.Paid : LoanStatus.Active;
    }

    private void Expect(LoanStatus status)
    {
        if (Status != status)
        {
            throw new InvalidOperationException($"Expected loan status {status}, found {Status}.");
        }
    }
}

/// <summary>Rev. 2 table 7 - «أقساط القرض». Generated at payout approval by <see cref="LoanScheduleBuilder"/>.
/// <see cref="PaidAmount"/> always equals the sum of the live allocations pointing at it; <c>CHECK (PaidAmount BETWEEN 0
/// AND Amount)</c>.</summary>
internal sealed class LoanInstallment : Entity, IAuditable
{
    private LoanInstallment()
    {
    }

    public Guid LoanId { get; private set; }
    public int SeqNo { get; private set; }
    public DateOnly DueDate { get; private set; }
    public decimal Amount { get; private set; }
    public decimal PaidAmount { get; private set; }

    public decimal Open => Amount - PaidAmount;

    public static LoanInstallment Create(Guid loanId, int seqNo, DateOnly dueDate, decimal amount)
    {
        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "An installment is positive.");
        }

        return new LoanInstallment { LoanId = loanId, SeqNo = seqNo, DueDate = dueDate, Amount = amount };
    }

    public void SetPaid(decimal paidAmount)
    {
        if (paidAmount < 0 || paidAmount > Amount)
        {
            throw new ArgumentOutOfRangeException(nameof(paidAmount), "The paid amount is between 0 and the installment.");
        }

        PaidAmount = paidAmount;
    }
}

/// <summary>Rev. 2 table 8 - the <c>SponsorshipAllocations</c> shape: the part of an approved collection (an Income
/// <c>FinancialTransaction</c> with <c>LoanId</c>) applied to one installment, oldest first. A reversed collection marks
/// its rows reversed (<see cref="ReversedByTransactionId"/> = the reversal).
/// <para>R2-FIX-1: an <see cref="IsOpening"/> row is the collected-so-far of an opening loan - no document
/// (<see cref="TransactionId"/> null; CHECK <c>"IsOpening" = ("TransactionId" IS NULL)</c>). A re-pack (I-2) reverses the
/// live rows with the collection reversal that caused it and inserts the new layout with the same source.</para></summary>
internal sealed class LoanAllocation : Entity, IAuditable
{
    private LoanAllocation()
    {
    }

    public Guid? TransactionId { get; private set; }
    public bool IsOpening { get; private set; }
    public Guid LoanId { get; private set; }
    public Guid InstallmentId { get; private set; }
    public decimal Amount { get; private set; }
    public DateTime AllocatedAtUtc { get; private set; }
    public bool IsReversed { get; private set; }
    public Guid? ReversedByTransactionId { get; private set; }
    public DateTime? ReversedAtUtc { get; private set; }

    public static LoanAllocation Allocate(Guid transactionId, Guid loanId, Guid installmentId, decimal amount, DateTime nowUtc) =>
        Create(transactionId, loanId, installmentId, amount, nowUtc);

    /// <summary>R2-FIX-1 (I-1): part of an opening loan's collected-so-far - no document.</summary>
    public static LoanAllocation Opening(Guid loanId, Guid installmentId, decimal amount, DateTime nowUtc) =>
        Create(null, loanId, installmentId, amount, nowUtc);

    /// <summary>R2-FIX-1 (I-2): the same source (document or opening) laid again on <paramref name="installmentId"/>.</summary>
    public static LoanAllocation Relay(Guid? transactionId, Guid loanId, Guid installmentId, decimal amount, DateTime nowUtc) =>
        Create(transactionId, loanId, installmentId, amount, nowUtc);

    private static LoanAllocation Create(Guid? transactionId, Guid loanId, Guid installmentId, decimal amount, DateTime nowUtc)
    {
        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "An allocation is positive.");
        }

        return new LoanAllocation
        {
            TransactionId = transactionId,
            IsOpening = transactionId is null,
            LoanId = loanId,
            InstallmentId = installmentId,
            Amount = amount,
            AllocatedAtUtc = nowUtc,
        };
    }

    public void Reverse(Guid reversalId, DateTime nowUtc)
    {
        if (IsReversed)
        {
            throw new InvalidOperationException("The allocation is already reversed.");
        }

        IsReversed = true;
        ReversedByTransactionId = reversalId;
        ReversedAtUtc = nowUtc;
    }
}
