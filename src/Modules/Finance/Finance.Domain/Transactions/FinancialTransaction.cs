using Finance.Domain.Enums;
using Finance.Domain.Errors;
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
/// be null on a Draft (a vendor-receipt draft, D-FIN-20, or «حفظ كمسودة») or once it is Cancelled, and never after. A transfer
/// carries <see cref="FromAccountId"/> ≠ <see cref="ToAccountId"/>, each optional in the same way, and no category. A fund transfer
/// carries one <see cref="AccountId"/> and <see cref="FundId"/> ≠ <see cref="ToFundId"/>. A reversal carries
/// <see cref="ReversesTransactionId"/> and mirrors the original's accounts and funds.
/// </para>
/// <para>
/// <see cref="FundId"/> is the document's own fund: any active account can carry it. <see cref="ToFundId"/> is where the money of a
/// transfer arrives: the same fund, except on a fund transfer, a sponsor's move and a transfer posted before accounts served every
/// fund. <see cref="FundKind"/> is a copy of <see cref="FundId"/>'s kind. PNK D14: the kitchen and season dimension is gone
/// (the old <c>KitchenId</c>/<c>SeasonId</c> columns stay in the table, unmapped - BR-007).
/// </para>
/// </summary>
internal sealed class FinancialTransaction : Entity, IAuditable
{
    public const decimal MaxAmount = 100_000_000m;

    private FinancialTransaction()
    {
    }

    private FinancialTransaction(Guid id)
        : base(id)
    {
    }

    public string Number { get; private set; } = null!;
    public TransactionType Type { get; private set; }

    /// <summary>«المصدر»: the module the document came from. Set by the factory, never edited.</summary>
    public TransactionSource Source { get; private set; }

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
    public Guid? PayeeFamilyId { get; private set; }
    public string? PayeeText { get; private set; }
    public string? Reference { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>Rev. 2: a loan payout (Expense) or collection (Income), and the reversal of one.</summary>
    public Guid? LoanId { get; private set; }

    /// <summary>PTY: the pocket move a cross-fund transfer belongs to - its party rows are the move's, never the
    /// Association's.</summary>
    public Guid? PartyMoveId { get; private set; }

    /// <summary>Rev. 2: the WeOwe / OwedToUs simple entry this expense pays or this income collects.</summary>
    public Guid? SettlesEntryId { get; private set; }

    /// <summary>Rev. 2: the payroll posting whose net pay this expense is.</summary>
    public Guid? PayrollPostingId { get; private set; }

    public Guid? SourceReceiptId { get; private set; }
    public Guid? SourcePurchaseOrderId { get; private set; }

    /// <summary>KOC: the kitchen «تكلفة أخرى» this system expense pays (its id is the cost's pre-assigned expense id).</summary>
    public Guid? SourceKitchenCostId { get; private set; }

    /// <summary>INT-1: the sponsorship payment (Income) or cash order (Expense) in the Beneficiaries <c>spn</c> engine this
    /// system document records. Amount, fund and parties stay as the sponsorship set them (<see cref="IsSponsorshipDocument"/>).</summary>
    public Guid? SourceSponsorshipDocumentId { get; private set; }
    // REVIEW-2026-12 (M3): ProductionOrderId (never consumed) is unmapped - the column stays as history (BR-007).
    public Guid? ReconciliationId { get; private set; }
    public Guid? ReversesTransactionId { get; private set; }
    public Guid? ReversedByTransactionId { get; private set; }

    /// <summary>The document this one was posted together with, and is undone with, never alone: the payment a fund transfer
    /// completed, or that payment's reversal.</summary>
    public Guid? PartOfTransactionId { get; private set; }

    /// <summary>Who confirmed that this document may take a fund below zero; null when it did not.</summary>
    public Guid? BelowZeroConfirmedBy { get; private set; }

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
    // Base requires a TransactionSource, so a new way to make a document can't forget its «المصدر».

    public static Result<FinancialTransaction> NewIncome(
        string number, DateOnly date, decimal amount, Guid? accountId, Guid fundId, FundKind fundKind, Guid? categoryId,
        PaymentMethod? paymentMethod, Guid? sourceSupplierId, string? sourceText, string? reference, string? notes,
        Guid createdBy, TransactionSource source, Guid? loanId = null, Guid? settlesEntryId = null)
    {
        Result<FinancialTransaction> created = Base(number, TransactionType.Income, source, date, amount, fundId, fundKind, createdBy);
        if (created.IsFailure)
        {
            return created;
        }

        FinancialTransaction t = created.Value!;
        t.AccountId = accountId;
        t.CategoryId = categoryId;
        t.PaymentMethod = paymentMethod;
        t.SourceSupplierId = sourceSupplierId;
        t.SourceText = sourceText;
        t.Reference = reference;
        t.Notes = notes;
        t.LoanId = loanId;
        t.SettlesEntryId = settlesEntryId;
        return t.Created(TransactionStatus.Draft, createdBy);
    }

    public static Result<FinancialTransaction> NewExpense(
        string number, DateOnly date, decimal amount, Guid? accountId, Guid fundId, FundKind fundKind, Guid? categoryId,
        PaymentMethod? paymentMethod, Guid? payeeSupplierId, Guid? payeeFamilyId, string? payeeText, string? reference,
        string? notes, Guid createdBy, TransactionSource source,
        Guid? loanId = null, Guid? settlesEntryId = null, Guid? payrollPostingId = null)
    {
        Result<FinancialTransaction> created = Base(number, TransactionType.Expense, source, date, amount, fundId, fundKind, createdBy);
        if (created.IsFailure)
        {
            return created;
        }

        FinancialTransaction t = created.Value!;
        t.AccountId = accountId;
        t.CategoryId = categoryId;
        t.PaymentMethod = paymentMethod;
        t.PayeeSupplierId = payeeSupplierId;
        t.PayeeFamilyId = payeeFamilyId;
        t.PayeeText = payeeText;
        t.Reference = reference;
        t.Notes = notes;
        t.LoanId = loanId;
        t.SettlesEntryId = settlesEntryId;
        t.PayrollPostingId = payrollPostingId;
        return t.Created(TransactionStatus.Draft, createdBy);
    }

    /// <summary>D-FIN-20 / O5: the Draft expense the vendor-receipt event creates. No account yet (the accountant picks
    /// it before submitting); the category may be missing, in which case <see cref="NeedsReview"/> says why (R9).
    /// <paramref name="amount"/> may be 0 («بلا سعر») - submit refuses it until an amount is set.
    /// <paramref name="forKitchen"/> (its purchase order or its warehouse is the kitchen's) decides the «المصدر».</summary>
    public static Result<FinancialTransaction> NewSystemExpenseDraft(
        string number, DateOnly date, decimal amount, Guid fundId, FundKind fundKind, Guid? categoryId, Guid payeeSupplierId,
        Guid sourceReceiptId, Guid? sourcePurchaseOrderId, bool forKitchen, string reference, string? notes,
        string? needsReviewReason)
    {
        Result<FinancialTransaction> created = Base(number, TransactionType.Expense, ReceiptSource(forKitchen), date, amount, fundId, fundKind, createdBy: null);
        if (created.IsFailure)
        {
            return created;
        }

        FinancialTransaction t = created.Value!;
        t.IsSystemGenerated = true;
        t.CategoryId = categoryId;
        t.PayeeSupplierId = payeeSupplierId;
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

    /// <summary>PO-6S (G1): the Draft income a confirmed purchase return creates - the vendor owes the association the
    /// returned goods' value. <c>SourceReceiptId</c> is the return document's id (unique, like a receipt's), so the same
    /// cancel rule finds it. No account yet; <paramref name="amount"/> may be 0 («بلا سعر»). <paramref name="forKitchen"/> as on
    /// the receipt.</summary>
    public static Result<FinancialTransaction> NewSystemPurchaseReturnDraft(
        string number, DateOnly date, decimal amount, Guid fundId, FundKind fundKind, Guid? categoryId, Guid sourceSupplierId,
        Guid sourceReturnId, Guid? sourcePurchaseOrderId, bool forKitchen, string reference, string? notes, string? needsReviewReason)
    {
        Result<FinancialTransaction> created = Base(number, TransactionType.Income, ReceiptSource(forKitchen), date, amount, fundId, fundKind, createdBy: null);
        if (created.IsFailure)
        {
            return created;
        }

        FinancialTransaction t = created.Value!;
        t.IsSystemGenerated = true;
        t.CategoryId = categoryId;
        t.SourceSupplierId = sourceSupplierId;
        t.SourceReceiptId = sourceReturnId;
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

    /// <summary>KOC: the Draft expense a kitchen production request's «تكلفة أخرى» creates on the Kitchen fund. Its id is
    /// the one the kitchen assigned (idempotency across the outbox); no account yet - the finance manager picks it and
    /// submits. Amount, kitchen and season stay as the kitchen set them (<see cref="IsKitchenCost"/>).</summary>
    public static Result<FinancialTransaction> NewKitchenCostDraft(
        Guid id, string number, DateOnly date, decimal amount, Guid fundId, FundKind fundKind, Guid? categoryId, Guid kitchenCostId,
        string payeeText, string reference, string? notes, string? needsReviewReason)
    {
        if (id == Guid.Empty || kitchenCostId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (amount <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Result<FinancialTransaction> created = Base(number, TransactionType.Expense, TransactionSource.Kitchen, date, amount, fundId, fundKind, createdBy: null, id: id);
        if (created.IsFailure)
        {
            return created;
        }

        FinancialTransaction t = created.Value!;
        t.IsSystemGenerated = true;
        t.CategoryId = categoryId;
        t.SourceKitchenCostId = kitchenCostId;
        t.PayeeText = payeeText;
        t.Reference = reference;
        t.Notes = notes;
        if (needsReviewReason is not null)
        {
            t.NeedsReview = true;
            t.NeedsReviewReason = needsReviewReason;
        }

        return t.Created(TransactionStatus.Draft, employeeId: null);
    }

    public bool IsKitchenCost => SourceKitchenCostId is not null;

    /// <summary>INT-1: the Draft income (a confirmed sponsor payment) or expense (an executed cash order) a sponsorship
    /// sends to its fund. No account yet - the accountant picks it and submits; the amount and the fund stay as the
    /// sponsorship set them. <paramref name="amount"/> is capped by the caller and must be positive.</summary>
    public static Result<FinancialTransaction> NewSponsorshipDraft(
        TransactionType type, string number, DateOnly date, decimal amount, Guid fundId, FundKind fundKind, Guid? categoryId,
        Guid sourceSponsorshipDocumentId, Guid? sourceSupplierId, Guid? payeeSupplierId, Guid? payeeFamilyId, string? partyText,
        string reference, string? notes, string? needsReviewReason)
    {
        if (type is not (TransactionType.Income or TransactionType.Expense))
        {
            return DomainErrors.ValueInvalid;
        }

        if (sourceSponsorshipDocumentId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (amount <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Result<FinancialTransaction> created = Base(number, type, TransactionSource.Sponsorships, date, amount, fundId, fundKind, createdBy: null);
        if (created.IsFailure)
        {
            return created;
        }

        FinancialTransaction t = created.Value!;
        t.IsSystemGenerated = true;
        t.CategoryId = categoryId;
        t.SourceSponsorshipDocumentId = sourceSponsorshipDocumentId;
        if (type == TransactionType.Income)
        {
            t.SourceSupplierId = sourceSupplierId;
            t.SourceText = partyText;
        }
        else
        {
            t.PayeeSupplierId = payeeSupplierId;
            t.PayeeFamilyId = payeeFamilyId;
            t.PayeeText = partyText;
        }

        t.Reference = reference;
        t.Notes = notes;
        if (needsReviewReason is not null)
        {
            t.NeedsReview = true;
            t.NeedsReviewReason = needsReviewReason;
        }

        return t.Created(TransactionStatus.Draft, employeeId: null);
    }

    public bool IsSponsorshipDocument => SourceSponsorshipDocumentId is not null;

    /// <summary>PTY decision 14: the sponsorship posts its own Draft at once - the account the user picked is set here
    /// (Draft only), then the document goes through the normal submit + approval path.</summary>
    public Result AssignAccount(Guid accountId)
    {
        Result draft = EnsureDraft();
        if (draft.IsFailure)
        {
            return draft.Error;
        }

        if (accountId == Guid.Empty || Type is not (TransactionType.Income or TransactionType.Expense))
        {
            return DomainErrors.ValueInvalid;
        }

        AccountId = accountId;
        return Result.Success();
    }

    /// <summary>INT-2: the production line moved to another fund while this kitchen cost's expense is still a Draft - the
    /// expense follows it.</summary>
    public Result MoveKitchenCostDraftToFund(Guid fundId, FundKind fundKind)
    {
        Result draft = EnsureDraft();
        if (draft.IsFailure)
        {
            return draft.Error;
        }

        if (!IsKitchenCost || fundId == Guid.Empty)
        {
            return DomainErrors.ValueInvalid;
        }

        if (FundId != fundId)
        {
            FundId = fundId;
            FundKind = fundKind;
        }

        return Result.Success();
    }

    /// <summary>Why this document keeps the fund it has, or null: a loan's, a sponsorship's and a settlement's fund is their
    /// record's, a transfer between two funds is about those two, a correction's is the fund it corrects.</summary>
    public Error? KeepsFundBecause => this switch
    {
        { LoanId: not null } => TransactionErrors.FundFixedLoan,
        { IsSponsorshipDocument: true } => TransactionErrors.FundFixedSponsorship,
        { SettlesEntryId: not null } => TransactionErrors.FundFixedSettlement,
        { IsInterFund: true, Type: not TransactionType.Reversal } => TransactionErrors.FundFixedTransfer,
        { Type: not (TransactionType.Income or TransactionType.Expense or TransactionType.Transfer) } => TransactionErrors.FundFixedCorrection,
        _ => null,
    };

    /// <summary>Moves a Draft to another fund. Its account stays; the category goes when it does not fit the new fund
    /// (<paramref name="keepCategory"/>, the caller's check). What the old fund's stop flagged is over.</summary>
    public Result ChangeFund(Guid fundId, FundKind fundKind, bool keepCategory)
    {
        if (Status != TransactionStatus.Draft)
        {
            return TransactionErrors.NotEditable;
        }

        if (KeepsFundBecause is Error kept)
        {
            return kept;
        }

        if (FundId == fundId)
        {
            return TransactionErrors.FundUnchanged;
        }

        FundId = fundId;
        FundKind = fundKind;
        ToFundId = ToFundId is null ? null : fundId;
        CategoryId = keepCategory ? CategoryId : null;
        DropReviewReason(FundInactiveReason);
        return Result.Success();
    }

    /// <summary>KOC: the kitchen changed its cost while the expense is still a Draft - amount and texts follow it.</summary>
    public Result UpdateKitchenCostDraft(decimal amount, string payeeText, string reference, string? notes)
    {
        Result draft = EnsureDraft();
        if (draft.IsFailure)
        {
            return draft.Error;
        }

        if (!IsKitchenCost || amount <= 0 || amount > MaxAmount)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Amount = amount;
        PayeeText = payeeText;
        Reference = reference;
        Notes = notes;
        return Result.Success();
    }

    public static Result<FinancialTransaction> NewTransfer(
        string number, DateOnly date, decimal amount, Guid? fromAccountId, Guid fundId, FundKind fundKind, Guid? toAccountId,
        Guid? toFundId, PaymentMethod? paymentMethod, string? reference, string? notes, Guid createdBy)
    {
        if (fromAccountId is not null && fromAccountId == toAccountId)
        {
            return DomainErrors.ValueInvalid;
        }

        Result<FinancialTransaction> created = Base(number, TransactionType.Transfer, TransactionSource.Manual, date, amount, fundId, fundKind, createdBy);
        if (created.IsFailure)
        {
            return created;
        }

        FinancialTransaction t = created.Value!;
        t.FromAccountId = fromAccountId;
        t.ToAccountId = toAccountId;
        t.ToFundId = toFundId;
        t.IsInterFund = InterFund(fromAccountId, fundId, toFundId);
        t.PaymentMethod = paymentMethod;
        t.Reference = reference;
        t.Notes = notes;
        return t.Created(TransactionStatus.Draft, createdBy);
    }

    /// <summary>«تحويل بين الصناديق»: <paramref name="fundId"/> gives and <paramref name="toFundId"/> takes, inside one account
    /// (optional on a Draft). <paramref name="source"/> is the completed document's when it completes one.</summary>
    public static Result<FinancialTransaction> NewFundTransfer(
        string number, DateOnly date, decimal amount, Guid? accountId, Guid fundId, FundKind fundKind, Guid toFundId,
        string? reference, string? notes, Guid createdBy, TransactionSource source)
    {
        if (fundId == toFundId)
        {
            return TransactionErrors.SameFund;
        }

        Result<FinancialTransaction> created = Base(number, TransactionType.FundTransfer, source, date, amount, fundId, fundKind, createdBy);
        if (created.IsFailure)
        {
            return created;
        }

        FinancialTransaction t = created.Value!;
        t.AccountId = accountId;
        t.ToFundId = toFundId;
        t.IsInterFund = true;
        t.Reference = reference;
        t.Notes = notes;
        return t.Created(TransactionStatus.Draft, createdBy);
    }

    /// <summary>Ties this Draft to the document it is posted with: a payment's rest from the general fund, or the undoing of one.</summary>
    public Result JoinTo(Guid transactionId)
    {
        Result draft = EnsureDraft();
        if (draft.IsFailure)
        {
            return draft.Error;
        }

        if (transactionId == Guid.Empty || transactionId == Id || !IsInterFund)
        {
            return DomainErrors.ValueInvalid;
        }

        PartOfTransactionId = transactionId;
        return Result.Success();
    }

    /// <summary>Known only once both sides are: with no paying account yet, the document's fund is only where it waits.</summary>
    private static bool InterFund(Guid? fromAccountId, Guid fundId, Guid? toFundId) =>
        fromAccountId is not null && toFundId is Guid to && to != fundId;

    /// <summary>F7: the reconciliation adjustment - system-generated, created PendingApproval and approved through
    /// <c>TransactionApproval</c> in the same database transaction as the reconciliation approval (N3).</summary>
    public static Result<FinancialTransaction> NewAdjustment(
        string number, DateOnly date, decimal amount, short sign, Guid accountId, Guid fundId, FundKind fundKind, Guid categoryId,
        Guid reconciliationId, string? notes, Guid createdBy, DateTime nowUtc)
    {
        if (sign is not (1 or -1))
        {
            return DomainErrors.ValueOutOfRange;
        }

        Result<FinancialTransaction> created = Base(number, TransactionType.Adjustment, TransactionSource.Manual, date, amount, fundId, fundKind, createdBy);
        if (created.IsFailure)
        {
            return created;
        }

        FinancialTransaction t = created.Value!;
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

    /// <summary>D-FIN-13: the reversal of an Approved document - created Draft (NOAPP), dated
    /// <paramref name="date"/> (today, R11), mirroring the original's accounts, amount, category, source and dimensions. Its
    /// approval posts the exact opposite ledger rows.</summary>
    public static Result<FinancialTransaction> NewReversal(
        string number, FinancialTransaction original, DateOnly date, string reason, Guid createdBy, DateTime nowUtc)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        if (original.Type == TransactionType.Reversal)
        {
            return TransactionErrors.CannotReverseReversal;
        }

        Result<FinancialTransaction> created = Base(number, TransactionType.Reversal, original.Source, date, original.Amount, original.FundId, original.FundKind, createdBy);
        if (created.IsFailure)
        {
            return created;
        }

        FinancialTransaction t = created.Value!;
        t.AccountId = original.AccountId;
        t.FromAccountId = original.FromAccountId;
        t.ToAccountId = original.ToAccountId;
        t.ToFundId = original.ToFundId;
        t.IsInterFund = original.IsInterFund;
        t.CategoryId = original.CategoryId;
        t.AdjustmentSign = original.AdjustmentSign;
        t.PaymentMethod = original.PaymentMethod;
        t.LoanId = original.LoanId;
        t.SettlesEntryId = original.SettlesEntryId;
        t.ReversesTransactionId = original.Id;
        t.ReversalReason = reason;
        t.Reference = original.Number;
        t.SubmittedBy = createdBy;
        t.SubmittedAtUtc = nowUtc;
        return t.Created(TransactionStatus.Draft, createdBy);
    }

    private static TransactionSource ReceiptSource(bool forKitchen) => forKitchen ? TransactionSource.Kitchen : TransactionSource.Inventory;

    private static Result<FinancialTransaction> Base(
        string number, TransactionType type, TransactionSource source, DateOnly date, decimal amount, Guid fundId, FundKind fundKind, Guid? createdBy,
        Guid? id = null)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (amount < 0 || amount > MaxAmount)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (fundId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new FinancialTransaction(id ?? Guid.CreateVersion7())
        {
            Number = number,
            Type = type,
            Source = source,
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

    public Result UpdateIncomeOrExpenseDraft(
        DateOnly date, decimal amount, Guid? accountId, Guid fundId, FundKind fundKind, Guid? categoryId, PaymentMethod? paymentMethod,
        Guid? sourceSupplierId, string? sourceText, Guid? payeeSupplierId, Guid? payeeFamilyId, string? payeeText,
        string? reference, string? notes)
    {
        Result ensureDraftResult4 = EnsureDraft();
        if (ensureDraftResult4.IsFailure)
        {
            return ensureDraftResult4.Error;
        }

        if (Type is not (TransactionType.Income or TransactionType.Expense))
        {
            return TransactionErrors.NotEditable;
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
        PayeeFamilyId = Type == TransactionType.Expense ? payeeFamilyId : null;
        PayeeText = Type == TransactionType.Expense ? payeeText : null;
        Reference = reference;
        Notes = notes;

        return Result.Success();
    }

    public Result UpdateTransferDraft(
        DateOnly date, decimal amount, Guid? fromAccountId, Guid fundId, FundKind fundKind, Guid? toAccountId, Guid? toFundId,
        PaymentMethod? paymentMethod, string? reference, string? notes)
    {
        Result ensureDraftResult3 = EnsureDraft();
        if (ensureDraftResult3.IsFailure)
        {
            return ensureDraftResult3.Error;
        }

        if (Type != TransactionType.Transfer)
        {
            return TransactionErrors.NotEditable;
        }

        if (fromAccountId is not null && fromAccountId == toAccountId)
        {
            return DomainErrors.ValueInvalid;
        }

        Date = date;
        Amount = amount;
        FromAccountId = fromAccountId;
        FundId = fundId;
        FundKind = fundKind;
        ToAccountId = toAccountId;
        ToFundId = toFundId;
        IsInterFund = InterFund(fromAccountId, fundId, toFundId);
        PaymentMethod = paymentMethod;
        Reference = reference;
        Notes = notes;

        return Result.Success();
    }

    public Result UpdateFundTransferDraft(
        DateOnly date, decimal amount, Guid? accountId, Guid fundId, FundKind fundKind, Guid toFundId, string? reference, string? notes)
    {
        Result draft = EnsureDraft();
        if (draft.IsFailure)
        {
            return draft.Error;
        }

        if (Type != TransactionType.FundTransfer)
        {
            return TransactionErrors.NotEditable;
        }

        if (fundId == toFundId)
        {
            return TransactionErrors.SameFund;
        }

        Date = date;
        Amount = amount;
        AccountId = accountId;
        FundId = fundId;
        FundKind = fundKind;
        ToFundId = toFundId;
        Reference = reference;
        Notes = notes;

        return Result.Success();
    }

    public Result SetAttachment(string path, string fileName, string contentType)
    {
        Result ensureDraftResult2 = EnsureDraft();
        if (ensureDraftResult2.IsFailure)
        {
            return ensureDraftResult2.Error;
        }

        if (DomainErrors.Blank(path))
        {
            return DomainErrors.ValueRequired;
        }

        AttachmentPath = path;
        AttachmentFileName = fileName;
        AttachmentContentType = contentType;

        return Result.Success();
    }

    public Result ClearAttachment()
    {
        Result ensureDraftResult = EnsureDraft();
        if (ensureDraftResult.IsFailure)
        {
            return ensureDraftResult.Error;
        }

        AttachmentPath = null;
        AttachmentFileName = null;
        AttachmentContentType = null;

        return Result.Success();
    }

    /// <summary>PTY phase 4: marks a Draft transfer as one pocket move (its party rows carry the move id).</summary>
    public Result SetPartyMove(Guid moveId)
    {
        if (moveId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (Type is not (TransactionType.Transfer or TransactionType.FundTransfer))
        {
            return DomainErrors.ValueInvalid;
        }

        Result draft = EnsureDraft();
        if (draft.IsFailure)
        {
            return draft;
        }

        PartyMoveId = moveId;
        return Result.Success();
    }

    private Result EnsureDraft()
    {
        if (Status != TransactionStatus.Draft)
        {
            return TransactionErrors.NotEditable;
        }

        return Result.Success();
    }

    // ---------------- workflow ----------------

    public Result Submit(Guid employeeId, DateTime nowUtc)
    {
        Result moveResult3 = Move(TransactionStatus.Draft, TransactionStatus.PendingApproval, employeeId, null);
        if (moveResult3.IsFailure)
        {
            return moveResult3.Error;
        }

        SubmittedBy = employeeId;
        SubmittedAtUtc = nowUtc;

        return Result.Success();
    }

    public Result Approve(Guid employeeId, DateTime nowUtc)
    {
        Result moveResult2 = Move(TransactionStatus.PendingApproval, TransactionStatus.Approved, employeeId, null);
        if (moveResult2.IsFailure)
        {
            return moveResult2.Error;
        }

        ApprovedBy = employeeId;
        ApprovedAtUtc = nowUtc;

        return Result.Success();
    }

    public Result Reject(Guid employeeId, DateTime nowUtc, string reason)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Result moveResult = Move(TransactionStatus.PendingApproval, TransactionStatus.Rejected, employeeId, reason);
        if (moveResult.IsFailure)
        {
            return moveResult.Error;
        }

        RejectedBy = employeeId;
        RejectedAtUtc = nowUtc;
        RejectReason = reason;

        return Result.Success();
    }

    /// <summary>Draft or PendingApproval → Cancelled. A null <paramref name="employeeId"/> is the system (a vendor
    /// receipt was cancelled, F6).</summary>
    public Result Cancel(Guid? employeeId, DateTime nowUtc, string? reason)
    {
        if (Status is not (TransactionStatus.Draft or TransactionStatus.PendingApproval))
        {
            return TransactionErrors.InvalidTransition;
        }

        TransactionStatus from = Status;
        Status = TransactionStatus.Cancelled;
        CancelledBy = employeeId;
        CancelledAtUtc = nowUtc;
        CancelReason = reason;
        AddDomainEvent(new TransactionStatusChanged(Id, from, TransactionStatus.Cancelled, employeeId, reason));

        return Result.Success();
    }

    /// <summary>Records who accepted that this posting takes a fund below zero. Called by the approval only.</summary>
    public Result ConfirmBelowZero(Guid employeeId)
    {
        if (Status is not (TransactionStatus.PendingApproval or TransactionStatus.Approved))
        {
            return TransactionErrors.InvalidTransition;
        }

        BelowZeroConfirmedBy = employeeId;

        return Result.Success();
    }

    /// <summary>
    /// FIN-FIX-1 (C6): a reversal is dated the day it is APPROVED, not the day it was created (R11's "dated today" at the
    /// moment the money moves) - so a reconciliation approved while it waited can never leave it stuck in a period locked
    /// meanwhile. Called by the approval only, after the account lock and before the period-lock check.
    /// </summary>
    public Result RedateReversal(DateOnly date)
    {
        if (Type != TransactionType.Reversal || Status != TransactionStatus.PendingApproval)
        {
            return TransactionErrors.InvalidTransition;
        }

        Date = date;

        return Result.Success();
    }

    /// <summary>Set on the original when its reversal is approved (D-FIN-13: a document is reversed at most once).</summary>
    public Result MarkReversedBy(Guid reversalId)
    {
        if (Status != TransactionStatus.Approved || ReversedByTransactionId is not null)
        {
            return TransactionErrors.AlreadyReversed;
        }

        ReversedByTransactionId = reversalId;

        return Result.Success();
    }

    /// <summary>The <c>NeedsReviewReason</c> column's length.</summary>
    public const int MaxNeedsReviewReasonLength = 500;

    /// <summary>
    /// R9 / D-FIN-20: something about a system document needs a person's attention. FIN-FIX-1 (C4): the reason is APPENDED
    /// to one already there («؛ » between them), never overwrites it; a reason already contained changes nothing, so a replay
    /// is a no-op. Capped at the column's length by trimming the older part - the new reason is always kept whole (the
    /// caller is an inbox handler, which must never throw for a business reason).
    /// </summary>
    public Result FlagNeedsReview(string reason)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        NeedsReview = true;
        if (NeedsReviewReason is { Length: > 0 } existing)
        {
            if (existing.Contains(reason, StringComparison.Ordinal))
            {
                return Result.Success();
            }

            int room = MaxNeedsReviewReasonLength - ReasonSeparator.Length - reason.Length;
            NeedsReviewReason = room > 0 ? existing[..Math.Min(existing.Length, room)] + ReasonSeparator + reason : reason[..Math.Min(reason.Length, MaxNeedsReviewReasonLength)];
            return Result.Success();
        }

        NeedsReviewReason = reason[..Math.Min(reason.Length, MaxNeedsReviewReasonLength)];

        return Result.Success();
    }

    /// <summary>The reason a system Draft carries when it was made on a stopped fund.</summary>
    public const string FundInactiveReason = "الصندوق غير نشط";

    private const string ReasonSeparator = "؛ ";

    private void DropReviewReason(string reason)
    {
        if (NeedsReviewReason?.Split(ReasonSeparator) is not { } reasons || !reasons.Contains(reason))
        {
            return;
        }

        string rest = string.Join(ReasonSeparator, reasons.Where(r => r != reason));
        NeedsReviewReason = rest.Length > 0 ? rest : null;
        NeedsReview = rest.Length > 0;
    }

    public void ClearNeedsReview()
    {
        NeedsReview = false;
        NeedsReviewReason = null;
    }

    private Result Move(TransactionStatus from, TransactionStatus to, Guid? employeeId, string? reason)
    {
        if (Status != from)
        {
            return TransactionErrors.InvalidTransition;
        }

        Status = to;
        AddDomainEvent(new TransactionStatusChanged(Id, from, to, employeeId, reason));

        return Result.Success();
    }
}
