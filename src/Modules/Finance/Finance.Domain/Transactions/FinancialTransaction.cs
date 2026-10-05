using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Transactions;

/// <summary>Raised by every status change of a <see cref="FinancialTransaction"/> (creation included, with a null
/// <see cref="FromStatus"/>). One handler writes the <see cref="TransactionStatusHistory"/> row in the same transaction.
/// A null <see cref="EmployeeId"/> means the system did it.</summary>
internal sealed record TransactionStatusChanged(
    Guid TransactionId, TransactionStatus? FromStatus, TransactionStatus ToStatus, Guid? EmployeeId, string? Reason) : IDomainEvent;

/// <summary>
/// Plan §1, table 5 - «الحركات المالية». One table for every money document: income, expense, transfer, adjustment and
/// reversal. D-FIN-11: only an <see cref="TransactionStatus.Approved"/> document has ledger rows, and nothing moves
/// money but <c>TransactionApproval</c> through <c>MoneyLedgerEngine</c>.
/// <para>
/// The shape per <see cref="Type"/> is enforced twice: by these factories, and by the database CHECK
/// <c>CK_FinancialTransactions_Shape</c>. Income/expense carry <see cref="AccountId"/> + <see cref="CategoryId"/>; both may
/// be null only on a system-generated Draft (the vendor-receipt draft, D-FIN-20) or once it is Cancelled. A transfer
/// carries <see cref="FromAccountId"/> ≠ <see cref="ToAccountId"/> and no category. A reversal carries
/// <see cref="ReversesTransactionId"/> and mirrors the original's accounts.
/// </para>
/// <para>
/// <see cref="FundId"/> is a copy of the account's fund (a transfer: the source fund, with <see cref="ToFundId"/> the
/// destination); <see cref="FundKind"/> is a copy of that fund's kind, so the kitchen-dimension CHECK
/// (<see cref="KitchenId"/>/<see cref="SeasonId"/> only on the Kitchen fund) can be enforced by the database.
/// </para>
/// </summary>
internal sealed class FinancialTransaction : Entity, IAuditable
{
    public const decimal MaxAmount = 100_000_000m;

    private FinancialTransaction()
    {
    }

    public string Number { get; private set; } = null!;
    public TransactionType Type { get; private set; }
    public DateOnly Date { get; private set; }
    public decimal Amount { get; private set; }

    public Guid? AccountId { get; private set; }
    public Guid? FromAccountId { get; private set; }
    public Guid? ToAccountId { get; private set; }
    public Guid FundId { get; private set; }
    public FundKind FundKind { get; private set; }
    public Guid? ToFundId { get; private set; }
    public bool IsInterFund { get; private set; }

    public Guid? CategoryId { get; private set; }

    /// <summary>+1 or -1 on an adjustment (and on the reversal of one); null otherwise.</summary>
    public short? AdjustmentSign { get; private set; }

    public PaymentMethod? PaymentMethod { get; private set; }

    public Guid? SourceSupplierId { get; private set; }
    public string? SourceText { get; private set; }
    public Guid? PayeeSupplierId { get; private set; }
    public Guid? PayeeBeneficiaryId { get; private set; }
    public string? PayeeText { get; private set; }
    public string? Reference { get; private set; }
    public string? Notes { get; private set; }

    public Guid? KitchenId { get; private set; }
    public Guid? SeasonId { get; private set; }
    public Guid? SponsorshipId { get; private set; }

    /// <summary>Rev. 2: a loan payout (Expense) or collection (Income), and the reversal of one.</summary>
    public Guid? LoanId { get; private set; }

    /// <summary>Rev. 2: the WeOwe / OwedToUs simple entry this expense pays or this income collects.</summary>
    public Guid? SettlesEntryId { get; private set; }

    /// <summary>Rev. 2: the payroll posting whose net pay this expense is.</summary>
    public Guid? PayrollPostingId { get; private set; }
    public Guid? SourceReceiptId { get; private set; }
    public Guid? SourcePurchaseOrderId { get; private set; }
    public Guid? ProductionOrderId { get; private set; }
    public Guid? ReconciliationId { get; private set; }
    public Guid? ReversesTransactionId { get; private set; }
    public Guid? ReversedByTransactionId { get; private set; }

    public TransactionStatus Status { get; private set; }
    public bool IsSystemGenerated { get; private set; }
    public bool NeedsReview { get; private set; }
    public string? NeedsReviewReason { get; private set; }

    public string? AttachmentPath { get; private set; }
    public string? AttachmentFileName { get; private set; }
    public string? AttachmentContentType { get; private set; }

    public Guid? CreatedBy { get; private set; }
    public Guid? SubmittedBy { get; private set; }
    public DateTime? SubmittedAtUtc { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }
    public Guid? RejectedBy { get; private set; }
    public DateTime? RejectedAtUtc { get; private set; }
    public string? RejectReason { get; private set; }
    public Guid? CancelledBy { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public string? CancelReason { get; private set; }

    /// <summary>On a <see cref="TransactionType.Reversal"/> document: why the original was reversed.</summary>
    public string? ReversalReason { get; private set; }

    /// <summary>True when <paramref name="accountId"/> is one of the accounts this document posts to.</summary>
    public bool TouchesAccount(Guid accountId) =>
        AccountId == accountId || FromAccountId == accountId || ToAccountId == accountId;

    // ---------------- factories ----------------

    public static FinancialTransaction NewIncome(
        string number, DateOnly date, decimal amount, Guid accountId, Guid fundId, FundKind fundKind, Guid categoryId,
        PaymentMethod? paymentMethod, Guid? sourceSupplierId, string? sourceText, string? reference, string? notes,
        Guid? kitchenId, Guid? seasonId, Guid? sponsorshipId, Guid createdBy, Guid? loanId = null, Guid? settlesEntryId = null)
    {
        FinancialTransaction t = Base(number, TransactionType.Income, date, amount, fundId, fundKind, createdBy);
        t.AccountId = accountId;
        t.CategoryId = categoryId;
        t.PaymentMethod = paymentMethod;
        t.SourceSupplierId = sourceSupplierId;
        t.SourceText = sourceText;
        t.Reference = reference;
        t.Notes = notes;
        t.KitchenId = kitchenId;
        t.SeasonId = seasonId;
        t.SponsorshipId = sponsorshipId;
        t.LoanId = loanId;
        t.SettlesEntryId = settlesEntryId;
        return t.Created(TransactionStatus.Draft, createdBy);
    }

    public static FinancialTransaction NewExpense(
        string number, DateOnly date, decimal amount, Guid accountId, Guid fundId, FundKind fundKind, Guid categoryId,
        PaymentMethod? paymentMethod, Guid? payeeSupplierId, Guid? payeeBeneficiaryId, string? payeeText, string? reference,
        string? notes, Guid? kitchenId, Guid? seasonId, Guid? sponsorshipId, Guid? productionOrderId, Guid createdBy,
        Guid? loanId = null, Guid? settlesEntryId = null, Guid? payrollPostingId = null)
    {
        FinancialTransaction t = Base(number, TransactionType.Expense, date, amount, fundId, fundKind, createdBy);
        t.AccountId = accountId;
        t.CategoryId = categoryId;
        t.PaymentMethod = paymentMethod;
        t.PayeeSupplierId = payeeSupplierId;
        t.PayeeBeneficiaryId = payeeBeneficiaryId;
        t.PayeeText = payeeText;
        t.Reference = reference;
        t.Notes = notes;
        t.KitchenId = kitchenId;
        t.SeasonId = seasonId;
        t.SponsorshipId = sponsorshipId;
        t.ProductionOrderId = productionOrderId;
        t.LoanId = loanId;
        t.SettlesEntryId = settlesEntryId;
        t.PayrollPostingId = payrollPostingId;
        return t.Created(TransactionStatus.Draft, createdBy);
    }

    /// <summary>D-FIN-20 / O5: the Draft expense the vendor-receipt event creates. No account yet (the accountant picks
    /// it before submitting); the category may be missing, in which case <see cref="NeedsReview"/> says why (R9).
    /// <paramref name="amount"/> may be 0 («بلا سعر») - submit refuses it until an amount is set.</summary>
    public static FinancialTransaction NewSystemExpenseDraft(
        string number, DateOnly date, decimal amount, Guid fundId, FundKind fundKind, Guid? categoryId, Guid payeeSupplierId,
        Guid? kitchenId, Guid? seasonId, Guid sourceReceiptId, Guid? sourcePurchaseOrderId, string reference, string? notes,
        string? needsReviewReason)
    {
        FinancialTransaction t = Base(number, TransactionType.Expense, date, amount, fundId, fundKind, createdBy: null);
        t.IsSystemGenerated = true;
        t.CategoryId = categoryId;
        t.PayeeSupplierId = payeeSupplierId;
        t.KitchenId = kitchenId;
        t.SeasonId = seasonId;
        t.SourceReceiptId = sourceReceiptId;
        t.SourcePurchaseOrderId = sourcePurchaseOrderId;
        t.Reference = reference;
        t.Notes = notes;
        if (needsReviewReason is not null)
        {
            t.NeedsReview = true;
            t.NeedsReviewReason = needsReviewReason;
        }

        return t.Created(TransactionStatus.Draft, employeeId: null);
    }

    public static FinancialTransaction NewTransfer(
        string number, DateOnly date, decimal amount, Guid fromAccountId, Guid fundId, FundKind fundKind, Guid toAccountId,
        Guid toFundId, PaymentMethod? paymentMethod, string? reference, string? notes, Guid createdBy)
    {
        if (fromAccountId == toAccountId)
        {
            throw new ArgumentException("A transfer needs two different accounts.", nameof(toAccountId));
        }

        FinancialTransaction t = Base(number, TransactionType.Transfer, date, amount, fundId, fundKind, createdBy);
        t.FromAccountId = fromAccountId;
        t.ToAccountId = toAccountId;
        t.ToFundId = toFundId;
        t.IsInterFund = toFundId != fundId;
        t.PaymentMethod = paymentMethod;
        t.Reference = reference;
        t.Notes = notes;
        return t.Created(TransactionStatus.Draft, createdBy);
    }

    /// <summary>F7: the reconciliation adjustment - system-generated, created PendingApproval and approved through
    /// <c>TransactionApproval</c> in the same database transaction as the reconciliation approval (N3).</summary>
    public static FinancialTransaction NewAdjustment(
        string number, DateOnly date, decimal amount, short sign, Guid accountId, Guid fundId, FundKind fundKind, Guid categoryId,
        Guid reconciliationId, string? notes, Guid createdBy, DateTime nowUtc)
    {
        if (sign is not (1 or -1))
        {
            throw new ArgumentOutOfRangeException(nameof(sign), "An adjustment sign is +1 or -1.");
        }

        FinancialTransaction t = Base(number, TransactionType.Adjustment, date, amount, fundId, fundKind, createdBy);
        t.IsSystemGenerated = true;
        t.AdjustmentSign = sign;
        t.AccountId = accountId;
        t.CategoryId = categoryId;
        t.ReconciliationId = reconciliationId;
        t.Notes = notes;
        t.SubmittedBy = createdBy;
        t.SubmittedAtUtc = nowUtc;
        return t.Created(TransactionStatus.PendingApproval, createdBy);
    }

    /// <summary>D-FIN-13: the reversal of an Approved document - created PendingApproval, dated
    /// <paramref name="date"/> (today, R11), mirroring the original's accounts, amount, category and dimensions. Its
    /// approval posts the exact opposite ledger rows.</summary>
    public static FinancialTransaction NewReversal(
        string number, FinancialTransaction original, DateOnly date, string reason, Guid createdBy, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (original.Type == TransactionType.Reversal)
        {
            throw new InvalidOperationException("A reversal cannot be reversed.");
        }

        FinancialTransaction t = Base(number, TransactionType.Reversal, date, original.Amount, original.FundId, original.FundKind, createdBy);
        t.AccountId = original.AccountId;
        t.FromAccountId = original.FromAccountId;
        t.ToAccountId = original.ToAccountId;
        t.ToFundId = original.ToFundId;
        t.IsInterFund = original.IsInterFund;
        t.CategoryId = original.CategoryId;
        t.AdjustmentSign = original.AdjustmentSign;
        t.PaymentMethod = original.PaymentMethod;
        t.KitchenId = original.KitchenId;
        t.SeasonId = original.SeasonId;
        t.SponsorshipId = original.SponsorshipId;
        t.LoanId = original.LoanId;
        t.SettlesEntryId = original.SettlesEntryId;
        t.ReversesTransactionId = original.Id;
        t.ReversalReason = reason;
        t.Reference = original.Number;
        t.SubmittedBy = createdBy;
        t.SubmittedAtUtc = nowUtc;
        return t.Created(TransactionStatus.PendingApproval, createdBy);
    }

    private static FinancialTransaction Base(
        string number, TransactionType type, DateOnly date, decimal amount, Guid fundId, FundKind fundKind, Guid? createdBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        if (amount < 0 || amount > MaxAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "An amount is between 0 and 100,000,000.");
        }

        if (fundId == Guid.Empty)
        {
            throw new ArgumentException("Fund id is required.", nameof(fundId));
        }

        return new FinancialTransaction
        {
            Number = number,
            Type = type,
            Date = date,
            Amount = amount,
            FundId = fundId,
            FundKind = fundKind,
            CreatedBy = createdBy,
        };
    }

    private FinancialTransaction Created(TransactionStatus status, Guid? employeeId)
    {
        Status = status;
        AddDomainEvent(new TransactionStatusChanged(Id, null, status, employeeId, null));
        return this;
    }

    // ---------------- Draft edits ----------------

    public void UpdateIncomeOrExpenseDraft(
        DateOnly date, decimal amount, Guid? accountId, Guid fundId, FundKind fundKind, Guid? categoryId, PaymentMethod? paymentMethod,
        Guid? sourceSupplierId, string? sourceText, Guid? payeeSupplierId, Guid? payeeBeneficiaryId, string? payeeText,
        string? reference, string? notes, Guid? kitchenId, Guid? seasonId)
    {
        EnsureDraft();
        if (Type is not (TransactionType.Income or TransactionType.Expense))
        {
            throw new InvalidOperationException("Only an income or an expense is edited this way.");
        }

        Date = date;
        Amount = amount;
        AccountId = accountId;
        FundId = fundId;
        FundKind = fundKind;
        CategoryId = categoryId;
        PaymentMethod = paymentMethod;
        SourceSupplierId = Type == TransactionType.Income ? sourceSupplierId : null;
        SourceText = Type == TransactionType.Income ? sourceText : null;
        PayeeSupplierId = Type == TransactionType.Expense ? payeeSupplierId : null;
        PayeeBeneficiaryId = Type == TransactionType.Expense ? payeeBeneficiaryId : null;
        PayeeText = Type == TransactionType.Expense ? payeeText : null;
        Reference = reference;
        Notes = notes;
        KitchenId = kitchenId;
        SeasonId = seasonId;
    }

    public void UpdateTransferDraft(
        DateOnly date, decimal amount, Guid fromAccountId, Guid fundId, FundKind fundKind, Guid toAccountId, Guid toFundId,
        PaymentMethod? paymentMethod, string? reference, string? notes)
    {
        EnsureDraft();
        if (Type != TransactionType.Transfer)
        {
            throw new InvalidOperationException("Only a transfer is edited this way.");
        }

        if (fromAccountId == toAccountId)
        {
            throw new ArgumentException("A transfer needs two different accounts.", nameof(toAccountId));
        }

        Date = date;
        Amount = amount;
        FromAccountId = fromAccountId;
        FundId = fundId;
        FundKind = fundKind;
        ToAccountId = toAccountId;
        ToFundId = toFundId;
        IsInterFund = toFundId != fundId;
        PaymentMethod = paymentMethod;
        Reference = reference;
        Notes = notes;
    }

    public void SetAttachment(string path, string fileName, string contentType)
    {
        EnsureDraft();
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        AttachmentPath = path;
        AttachmentFileName = fileName;
        AttachmentContentType = contentType;
    }

    public void ClearAttachment()
    {
        EnsureDraft();
        AttachmentPath = null;
        AttachmentFileName = null;
        AttachmentContentType = null;
    }

    private void EnsureDraft()
    {
        if (Status != TransactionStatus.Draft)
        {
            throw new InvalidOperationException("Only a Draft can be edited.");
        }
    }

    // ---------------- workflow ----------------

    public void Submit(Guid employeeId, DateTime nowUtc)
    {
        Move(TransactionStatus.Draft, TransactionStatus.PendingApproval, employeeId, null);
        SubmittedBy = employeeId;
        SubmittedAtUtc = nowUtc;
    }

    public void Approve(Guid employeeId, DateTime nowUtc)
    {
        Move(TransactionStatus.PendingApproval, TransactionStatus.Approved, employeeId, null);
        ApprovedBy = employeeId;
        ApprovedAtUtc = nowUtc;
    }

    public void Reject(Guid employeeId, DateTime nowUtc, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Move(TransactionStatus.PendingApproval, TransactionStatus.Rejected, employeeId, reason);
        RejectedBy = employeeId;
        RejectedAtUtc = nowUtc;
        RejectReason = reason;
    }

    /// <summary>Draft or PendingApproval → Cancelled. A null <paramref name="employeeId"/> is the system (a vendor
    /// receipt was cancelled, F6).</summary>
    public void Cancel(Guid? employeeId, DateTime nowUtc, string? reason)
    {
        if (Status is not (TransactionStatus.Draft or TransactionStatus.PendingApproval))
        {
            throw new InvalidOperationException("Only a Draft or a PendingApproval document can be cancelled.");
        }

        TransactionStatus from = Status;
        Status = TransactionStatus.Cancelled;
        CancelledBy = employeeId;
        CancelledAtUtc = nowUtc;
        CancelReason = reason;
        AddDomainEvent(new TransactionStatusChanged(Id, from, TransactionStatus.Cancelled, employeeId, reason));
    }

    /// <summary>
    /// FIN-FIX-1 (C6): a reversal is dated the day it is APPROVED, not the day it was created (R11's "dated today" at the
    /// moment the money moves) - so a reconciliation approved while it waited can never leave it stuck in a period locked
    /// meanwhile. Called by the approval only, after the account lock and before the period-lock check.
    /// </summary>
    public void RedateReversal(DateOnly date)
    {
        if (Type != TransactionType.Reversal || Status != TransactionStatus.PendingApproval)
        {
            throw new InvalidOperationException("Only a PendingApproval reversal is re-dated.");
        }

        Date = date;
    }

    /// <summary>Set on the original when its reversal is approved (D-FIN-13: a document is reversed at most once).</summary>
    public void MarkReversedBy(Guid reversalId)
    {
        if (Status != TransactionStatus.Approved || ReversedByTransactionId is not null)
        {
            throw new InvalidOperationException("Only an Approved, not-yet-reversed document can be marked reversed.");
        }

        ReversedByTransactionId = reversalId;
    }

    /// <summary>The <c>NeedsReviewReason</c> column's length.</summary>
    public const int MaxNeedsReviewReasonLength = 500;

    /// <summary>
    /// R9 / D-FIN-20: something about a system document needs a person's attention. FIN-FIX-1 (C4): the reason is APPENDED
    /// to one already there («؛ » between them), never overwrites it; a reason already contained changes nothing, so a replay
    /// is a no-op. Capped at the column's length by trimming the older part - the new reason is always kept whole (the
    /// caller is an inbox handler, which must never throw for a business reason).
    /// </summary>
    public void FlagNeedsReview(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        NeedsReview = true;
        if (NeedsReviewReason is { Length: > 0 } existing)
        {
            if (existing.Contains(reason, StringComparison.Ordinal))
            {
                return;
            }

            const string separator = "؛ ";
            int room = MaxNeedsReviewReasonLength - separator.Length - reason.Length;
            NeedsReviewReason = room > 0 ? existing[..Math.Min(existing.Length, room)] + separator + reason : reason[..Math.Min(reason.Length, MaxNeedsReviewReasonLength)];
            return;
        }

        NeedsReviewReason = reason[..Math.Min(reason.Length, MaxNeedsReviewReasonLength)];
    }

    public void ClearNeedsReview()
    {
        NeedsReview = false;
        NeedsReviewReason = null;
    }

    private void Move(TransactionStatus from, TransactionStatus to, Guid? employeeId, string? reason)
    {
        if (Status != from)
        {
            throw new InvalidOperationException($"Expected status {from}, found {Status}.");
        }

        Status = to;
        AddDomainEvent(new TransactionStatusChanged(Id, from, to, employeeId, reason));
    }
}
