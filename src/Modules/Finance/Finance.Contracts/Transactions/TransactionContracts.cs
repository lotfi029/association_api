using BuildingBlocks.Messaging;

namespace Finance.Contracts.Transactions;

/// <summary>One row of the register (plan §3 <c>GET /transactions</c>). <see cref="Type"/> Income / Expense / Transfer /
/// Adjustment / Reversal / FundTransfer; <see cref="Status"/> Draft / PendingApproval / Approved / Rejected / Cancelled.
/// R2-FIX-1 (A-1): the links a document carries - <see cref="LoanId"/> (a loan payout, collection or their reversal) with the
/// loan's <see cref="LoanNumber"/> and <see cref="BorrowerName"/>, and
/// <see cref="PayrollPostingId"/> (a payroll payment); null when not set. <see cref="Source"/> «المصدر» is always set:
/// Inventory / Kitchen / Needs / Sponsorships / Loans / Manual; a reversal has its original's. <see cref="ToFundNameAr"/> is the
/// other fund of a transfer between funds (and of its reversal); null on any other document, and when that fund is outside the
/// caller's scope.</summary>
public sealed record TransactionSummary(
    Guid Id, string Number, string Type, string Status, DateOnly Date, decimal Amount,
    Guid FundId, string FundNameAr, Guid? ToFundId, bool IsInterFund,
    Guid? AccountId, string? AccountNameAr, Guid? FromAccountId, string? FromAccountNameAr, Guid? ToAccountId, string? ToAccountNameAr,
    Guid? CategoryId, string? CategoryNameAr,
    bool IsSystemGenerated, bool NeedsReview, Guid? ReversesTransactionId, Guid? ReversedByTransactionId,
    Guid? CreatedBy, DateTime CreatedAtUtc, Guid? ApprovedBy, DateTime? ApprovedAtUtc, string Source,
    Guid? LoanId = null, string? LoanNumber = null, string? BorrowerName = null, Guid? PayrollPostingId = null,
    TransactionParty? Party = null, string? CounterpartyNameAr = null, string? Notes = null,
    string? ToFundNameAr = null);

public sealed record TransactionPage(IReadOnlyList<TransactionSummary> Items, int TotalCount, int Page, int PageSize);

/// <summary>Every field of one document, with the names the screens show (resolved in batch through the other modules'
/// Contracts). <see cref="HasAttachment"/> - download at <c>GET /transactions/{id}/attachment</c>. R2-FIX-1 (A-1): the
/// loan and payroll links, and <see cref="Source"/>, as on <see cref="TransactionSummary"/>. <see cref="Families"/>: the families an
/// order pays, each with its amount; null on any other document.</summary>
public sealed record TransactionDetail(
    Guid Id, string Number, string Type, string Status, DateOnly Date, decimal Amount,
    Guid FundId, string FundNameAr, string FundKind, Guid? ToFundId, string? ToFundNameAr, bool IsInterFund,
    Guid? AccountId, string? AccountNameAr, Guid? FromAccountId, string? FromAccountNameAr, Guid? ToAccountId, string? ToAccountNameAr,
    Guid? CategoryId, string? CategoryNameAr, short? AdjustmentSign, string? PaymentMethod,
    Guid? SourceSupplierId, string? SourceSupplierNameAr, string? SourceText,
    Guid? PayeeSupplierId, string? PayeeSupplierNameAr, Guid? PayeeFamilyId, string? PayeeFamilyNameAr, string? PayeeText,
    string? Reference, string? Notes,
    Guid? SourceReceiptId, Guid? SourcePurchaseOrderId, Guid? ReconciliationId,
    Guid? ReversesTransactionId, string? ReversesNumber, Guid? ReversedByTransactionId, string? ReversedByNumber, string? ReversalReason,
    bool IsSystemGenerated, bool NeedsReview, string? NeedsReviewReason, bool HasAttachment, string? AttachmentFileName,
    Guid? CreatedBy, string? CreatedByNameAr, DateTime CreatedAtUtc, Guid? SubmittedBy, DateTime? SubmittedAtUtc,
    Guid? ApprovedBy, string? ApprovedByNameAr, DateTime? ApprovedAtUtc, Guid? RejectedBy, DateTime? RejectedAtUtc, string? RejectReason,
    Guid? CancelledBy, DateTime? CancelledAtUtc, string? CancelReason, string Source,
    Guid? LoanId = null, string? LoanNumber = null, string? BorrowerName = null, Guid? PayrollPostingId = null,
    string? LockedBy = null, IReadOnlyList<TransactionFamilyItem>? Families = null, IReadOnlyList<TransactionNeedChip>? Needs = null,
    ReverseBlock? ReverseBlocked = null,
    IReadOnlyList<LinkedDocument>? Linked = null, Guid? BelowZeroConfirmedBy = null, string? BelowZeroConfirmedByNameAr = null);

/// <summary>The sponsor or the family a document is about, as its own fields name them; null when it names neither. An order for many
/// families names one of them and says there are others.</summary>
public sealed record TransactionParty(string Type, Guid? Id, string NameAr);

/// <summary>One family an order pays.</summary>
public sealed record TransactionFamilyItem(Guid FamilyId, string NameAr, decimal Amount);

/// <summary>association_docs#157: the other document of a payment and the transfer that completed it. <see cref="IsWhole"/>: this is the
/// payment, the document shown is its part. <see cref="FundNameAr"/>: the fund it takes from; null outside the caller's scope.</summary>
public sealed record LinkedDocument(Guid Id, string Number, string Type, decimal Amount, string? FundNameAr, bool IsWhole);

/// <summary>Why a posted document can't be reversed now: the code and the sentence «عكس» itself would answer. Null on a document
/// that can be reversed, and on one that is not posted.</summary>
public sealed record ReverseBlock(string Code, string Message);

/// <summary>NWF N3 (05 chips): a need this expense pays for. A health-sensitive need read without Members.Health has
/// <see cref="Hidden"/> true and no number («احتياج محجوب»).</summary>
public sealed record TransactionNeedChip(Guid? Id, string? Number, bool Hidden);

/// <summary>Filters (plan §3): all optional; <see cref="Type"/>/<see cref="Status"/>/<see cref="Source"/> by name (an unknown one is a 400).
/// <see cref="From"/>/<see cref="To"/> bound the document date, inclusive. <see cref="Search"/> matches the number, the reference, the
/// statement, the other party's name as the row shows it, or, when it is a number, exactly that amount. <see cref="SupplierId"/>
/// keeps the documents that pay this supplier or come from them.</summary>
public sealed record GetTransactionsQuery(
    string? Type, string? Status, Guid? FundId, Guid? AccountId, Guid? CategoryId,
    DateOnly? From, DateOnly? To, bool? NeedsReview, string? Search, int Page, int PageSize,
    string? PartyType = null, Guid? PartyId = null, bool? NeedsAction = null, bool? CreatedByMe = null, string? Source = null,
    Guid? SupplierId = null) : IQuery<TransactionPage>;

public sealed record GetTransactionQuery(Guid Id) : IQuery<TransactionDetail>;

/// <summary><see cref="FundId"/>: whose money it is; with none the Draft waits on the general fund. Any active account carries it.</summary>
public sealed record CreateIncomeCommand(
    DateOnly Date, decimal Amount, Guid? AccountId, Guid? CategoryId, string? PaymentMethod, Guid? SourceSupplierId, string? SourceText,
    string? Reference, string? Notes, Guid? FundId = null) : ICommand<Guid>;

/// <summary>As <see cref="CreateIncomeCommand"/>, paid to a supplier, a family or a name.</summary>
public sealed record CreateExpenseCommand(
    DateOnly Date, decimal Amount, Guid? AccountId, Guid? CategoryId, string? PaymentMethod, Guid? PayeeSupplierId, Guid? PayeeFamilyId,
    string? PayeeText, string? Reference, string? Notes, Guid? FundId = null) : ICommand<Guid>;

/// <summary>Like an income or an expense, a transfer is made as a Draft: the amount (0) and either account may wait. The
/// money stays <see cref="FundId"/>'s.</summary>
public sealed record CreateTransferCommand(
    DateOnly Date, decimal Amount, Guid? FromAccountId, Guid? ToAccountId, string? PaymentMethod, string? Reference, string? Notes,
    Guid? FundId = null) : ICommand<Guid>;

/// <summary>«تحويل بين الصناديق»: money of <see cref="FundId"/> becomes <see cref="ToFundId"/>'s, inside one account. A Draft; the amount
/// and the account may wait.</summary>
public sealed record CreateFundTransferCommand(
    DateOnly Date, decimal Amount, Guid FundId, Guid ToFundId, Guid? AccountId, string? Reference, string? Notes) : ICommand<Guid>;

/// <summary>Edits a Draft (FR-49). Income/expense use the account/category/source/payee fields; a transfer uses
/// <see cref="FromAccountId"/>/<see cref="ToAccountId"/>; one between funds <see cref="AccountId"/>/<see cref="FundId"/>/<see cref="ToFundId"/>.
/// With no <see cref="FundId"/> the document keeps its fund. Fields that do not apply to the document's type are ignored.</summary>
public sealed record UpdateTransactionCommand(
    Guid Id, DateOnly Date, decimal Amount, Guid? AccountId, Guid? CategoryId, string? PaymentMethod,
    Guid? SourceSupplierId, string? SourceText, Guid? PayeeSupplierId, Guid? PayeeFamilyId, string? PayeeText,
    string? Reference, string? Notes, Guid? FromAccountId, Guid? ToAccountId, Guid? FundId = null, Guid? ToFundId = null) : ICommand;

/// <summary>409 <c>Finance.FundShort</c> when the fund has too little; the same command with <see cref="Consent"/> goes on.</summary>
public sealed record SubmitTransactionCommand(Guid Id, FundConsent? Consent = null) : ICommand;

public sealed record CancelTransactionCommand(Guid Id, string? Reason) : ICommand;

/// <summary>D-FIN-13: creates the Reversal (Draft, dated today; posted by submit - NOAPP) and returns its id. With
/// <see cref="Post"/> (needs Finance.Transactions.Submit too) it is posted in the same transaction, or nothing changes.</summary>
public sealed record ReverseTransactionCommand(Guid Id, string Reason, bool Post = false, FundConsent? Consent = null) : ICommand<Guid>;

/// <summary>«تمت المراجعة»: clears the review flag of a posted document. Not for a loan collection (the loans route).</summary>
public sealed record ReviewTransactionCommand(Guid Id) : ICommand;

/// <summary>One line of a document's trail (FR-51): a status change (<see cref="Kind"/> <c>Status</c>) or an audit row of
/// the document itself (<c>Audit</c>, from <c>shared.audit_logs</c>).</summary>
public sealed record TransactionHistoryItem(
    DateTime AtUtc, string Kind, string? FromStatus, string? ToStatus, Guid? EmployeeId, string? EmployeeNameAr, string? Reason,
    string? AuditAction, string? ChangedColumns);

public sealed record GetTransactionHistoryQuery(Guid Id) : IQuery<IReadOnlyList<TransactionHistoryItem>>;

public sealed record UploadTransactionAttachmentCommand(Guid Id, byte[] Content, string FileName) : ICommand;

public sealed record RemoveTransactionAttachmentCommand(Guid Id) : ICommand;

public sealed record TransactionAttachmentFile(string FileName, string ContentType, string FullPath);

public sealed record GetTransactionAttachmentQuery(Guid Id) : IQuery<TransactionAttachmentFile>;

/// <summary>
/// Moves waiting documents to a running fund: the ones of <see cref="TransactionIds"/>, or everything that waits on
/// <see cref="FromFundId"/> (one of the two). Their account stays. A document that must keep its fund is
/// left as it is and answered with the reason; the rest are moved.
/// </summary>
public sealed record ChangeTransactionsFundCommand(Guid FundId, IReadOnlyList<Guid>? TransactionIds, Guid? FromFundId) : ICommand<ChangeFundResult>;

public sealed record ChangeFundResult(int Moved, IReadOnlyList<ChangeFundSkip> Skipped);

/// <summary><see cref="Number"/>: null when the caller has no such document in scope.</summary>
public sealed record ChangeFundSkip(Guid Id, string? Number, string Code, string Detail);
