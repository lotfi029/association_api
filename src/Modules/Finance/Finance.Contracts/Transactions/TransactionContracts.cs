using BuildingBlocks.Messaging;

namespace Finance.Contracts.Transactions;

/// <summary>One row of the register (plan §3 <c>GET /transactions</c>). <see cref="Type"/> Income / Expense / Transfer /
/// Adjustment / Reversal; <see cref="Status"/> Draft / PendingApproval / Approved / Rejected / Cancelled.
/// R2-FIX-1 (A-1): the links a document carries - <see cref="LoanId"/> (a loan payout, collection or their reversal) with the
/// loan's <see cref="LoanNumber"/> and <see cref="BorrowerName"/>, <see cref="SettlesEntryId"/> (a settlement) and
/// <see cref="PayrollPostingId"/> (a payroll payment); null when not set.</summary>
public sealed record TransactionSummary(
    Guid Id, string Number, string Type, string Status, DateOnly Date, decimal Amount,
    Guid FundId, string FundNameAr, Guid? ToFundId, bool IsInterFund,
    Guid? AccountId, string? AccountNameAr, Guid? FromAccountId, string? FromAccountNameAr, Guid? ToAccountId, string? ToAccountNameAr,
    Guid? CategoryId, string? CategoryNameAr, Guid? KitchenId, Guid? SeasonId, Guid? SponsorshipId,
    bool IsSystemGenerated, bool NeedsReview, Guid? ReversesTransactionId, Guid? ReversedByTransactionId,
    Guid? CreatedBy, DateTime CreatedAtUtc, Guid? ApprovedBy, DateTime? ApprovedAtUtc,
    Guid? LoanId = null, string? LoanNumber = null, string? BorrowerName = null, Guid? SettlesEntryId = null, Guid? PayrollPostingId = null);

public sealed record TransactionPage(IReadOnlyList<TransactionSummary> Items, int TotalCount, int Page, int PageSize);

/// <summary>Every field of one document, with the names the screens show (resolved in batch through the other modules'
/// Contracts). <see cref="HasAttachment"/> - download at <c>GET /transactions/{id}/attachment</c>. R2-FIX-1 (A-1): the
/// loan / settlement / payroll links as on <see cref="TransactionSummary"/>.</summary>
public sealed record TransactionDetail(
    Guid Id, string Number, string Type, string Status, DateOnly Date, decimal Amount,
    Guid FundId, string FundNameAr, string FundKind, Guid? ToFundId, string? ToFundNameAr, bool IsInterFund,
    Guid? AccountId, string? AccountNameAr, Guid? FromAccountId, string? FromAccountNameAr, Guid? ToAccountId, string? ToAccountNameAr,
    Guid? CategoryId, string? CategoryNameAr, short? AdjustmentSign, string? PaymentMethod,
    Guid? SourceSupplierId, string? SourceSupplierNameAr, string? SourceText,
    Guid? PayeeSupplierId, string? PayeeSupplierNameAr, Guid? PayeeBeneficiaryId, string? PayeeBeneficiaryNameAr, string? PayeeText,
    string? Reference, string? Notes, Guid? KitchenId, string? KitchenNameAr, Guid? SeasonId, string? SeasonNameAr,
    Guid? SponsorshipId, Guid? SourceReceiptId, Guid? SourcePurchaseOrderId, Guid? ProductionOrderId, Guid? ReconciliationId,
    Guid? ReversesTransactionId, string? ReversesNumber, Guid? ReversedByTransactionId, string? ReversedByNumber, string? ReversalReason,
    bool IsSystemGenerated, bool NeedsReview, string? NeedsReviewReason, bool HasAttachment, string? AttachmentFileName,
    Guid? CreatedBy, string? CreatedByNameAr, DateTime CreatedAtUtc, Guid? SubmittedBy, DateTime? SubmittedAtUtc,
    Guid? ApprovedBy, string? ApprovedByNameAr, DateTime? ApprovedAtUtc, Guid? RejectedBy, DateTime? RejectedAtUtc, string? RejectReason,
    Guid? CancelledBy, DateTime? CancelledAtUtc, string? CancelReason,
    Guid? LoanId = null, string? LoanNumber = null, string? BorrowerName = null, Guid? SettlesEntryId = null, Guid? PayrollPostingId = null);

/// <summary>Filters (plan §3): all optional; <see cref="Type"/>/<see cref="Status"/> by name (an unknown one is a 400).
/// <see cref="From"/>/<see cref="To"/> bound the document date, inclusive.</summary>
public sealed record GetTransactionsQuery(
    string? Type, string? Status, Guid? FundId, Guid? AccountId, Guid? CategoryId, Guid? KitchenId, Guid? SeasonId,
    DateOnly? From, DateOnly? To, bool? NeedsReview, string? Search, int Page, int PageSize) : IQuery<TransactionPage>;

public sealed record GetTransactionQuery(Guid Id) : IQuery<TransactionDetail>;

/// <summary>My approval queue: PendingApproval documents in scope that the caller may approve (their own excluded when
/// <c>Finance.RequireDifferentApprover</c> is on), oldest first.</summary>
public sealed record GetApprovalsQuery(int Page, int PageSize) : IQuery<TransactionPage>;

public sealed record CreateIncomeCommand(
    DateOnly Date, decimal Amount, Guid AccountId, Guid CategoryId, string? PaymentMethod, Guid? SourceSupplierId, string? SourceText,
    string? Reference, string? Notes, Guid? KitchenId, Guid? SeasonId, Guid? SettlesEntryId = null) : ICommand<Guid>;

/// <summary>Rev. 2: with <c>SettlesEntryId</c> the expense pays an approved WeOwe entry - its category is forced to «سداد
/// مستحقات» and its payee to the entry's party (<see cref="CategoryId"/> is then ignored).</summary>
public sealed record CreateExpenseCommand(
    DateOnly Date, decimal Amount, Guid AccountId, Guid CategoryId, string? PaymentMethod, Guid? PayeeSupplierId, Guid? PayeeBeneficiaryId,
    string? PayeeText, string? Reference, string? Notes, Guid? KitchenId, Guid? SeasonId, Guid? ProductionOrderId, Guid? SettlesEntryId = null) : ICommand<Guid>;

public sealed record CreateTransferCommand(
    DateOnly Date, decimal Amount, Guid FromAccountId, Guid ToAccountId, string? PaymentMethod, string? Reference, string? Notes) : ICommand<Guid>;

/// <summary>Edits a Draft (FR-49). Income/expense use the account/category/source/payee fields; a transfer uses
/// <see cref="FromAccountId"/>/<see cref="ToAccountId"/>. Fields that do not apply to the document's type are ignored.</summary>
public sealed record UpdateTransactionCommand(
    Guid Id, DateOnly Date, decimal Amount, Guid? AccountId, Guid? CategoryId, string? PaymentMethod,
    Guid? SourceSupplierId, string? SourceText, Guid? PayeeSupplierId, Guid? PayeeBeneficiaryId, string? PayeeText,
    string? Reference, string? Notes, Guid? KitchenId, Guid? SeasonId, Guid? FromAccountId, Guid? ToAccountId) : ICommand;

public sealed record SubmitTransactionCommand(Guid Id) : ICommand;

public sealed record ApproveTransactionCommand(Guid Id) : ICommand;

public sealed record RejectTransactionCommand(Guid Id, string Reason) : ICommand;

public sealed record CancelTransactionCommand(Guid Id, string? Reason) : ICommand;

/// <summary>D-FIN-13: creates the Reversal (PendingApproval, dated today) and returns its id.</summary>
public sealed record ReverseTransactionCommand(Guid Id, string Reason) : ICommand<Guid>;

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
