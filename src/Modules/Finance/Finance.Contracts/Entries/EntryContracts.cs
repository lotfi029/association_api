using BuildingBlocks.Messaging;

namespace Finance.Contracts.Entries;

/// <summary>
/// Rev. 2 §3.4 / SR-6: a simple entry moves one amount <b>from</b> a place <b>to</b> a place - never cash, never
/// <c>MoneyLedger</c>. <see cref="Template"/>: <c>Bill</c> (E1, WeOwe → ExpenseType), <c>OwedToUs</c> (E2, IncomeType →
/// OwedToUs), <c>Retype</c> (E3, the type of an approved document), <c>Opening</c> (E4), <c>Forgive</c> (E5, OwedToUs →
/// «إعفاءات وديون معدومة»), <c>Free</c> (E6, any places). The template fixes the places: E1-E3 and E5 ignore
/// <see cref="FromPlace"/>/<see cref="ToPlace"/>; E4 and E6 take them. Places: <c>ExpenseType</c>, <c>IncomeType</c>,
/// <c>WeOwe</c>, <c>OwedToUs</c>, <c>Assets</c>, <c>Loans</c>, <c>Opening</c>.
/// </summary>
public sealed record EntryInput(
    string Template, DateOnly Date, decimal Amount, Guid FundId, string? FromPlace, string? ToPlace, Guid? FromCategoryId, Guid? ToCategoryId,
    Guid? PartySupplierId, string? PartyText, Guid? RelatedTransactionId, Guid? SourceEntryId, string Description, string? Reason, string? Reference);

public sealed record CreateEntryCommand(EntryInput Entry) : ICommand<Guid>;

/// <summary>Draft only; the template never changes.</summary>
public sealed record UpdateEntryCommand(Guid Id, EntryInput Entry) : ICommand;

public sealed record SubmitEntryCommand(Guid Id) : ICommand;

public sealed record ApproveEntryCommand(Guid Id) : ICommand;

public sealed record RejectEntryCommand(Guid Id, string Reason) : ICommand;

public sealed record CancelEntryCommand(Guid Id) : ICommand;

/// <summary>Creates the mirror entry (From/To swapped), Pending; approving it marks the original Reversed.</summary>
public sealed record ReverseEntryCommand(Guid Id, string Reason) : ICommand<Guid>;

/// <summary>SR-6.5: the live effect sentence of a draft entry, built server-side - shown as-is.</summary>
public sealed record EntryPreview(string Sentence);

public sealed record PreviewEntryQuery(EntryInput Entry) : IQuery<EntryPreview>;

/// <summary>An entry as listed and shown. <see cref="OpenAmount"/> is set on an approved WeOwe / OwedToUs entry.</summary>
public sealed record EntryItem(
    Guid Id, string Number, string Template, DateOnly Date, decimal Amount, string FromPlace, string ToPlace, Guid? FromCategoryId,
    string? FromCategoryNameAr, Guid? ToCategoryId, string? ToCategoryNameAr, Guid? PartySupplierId, string? PartyName, Guid FundId,
    string FundNameAr, Guid? RelatedTransactionId, Guid? SourceEntryId, Guid? LoanId, Guid? PayrollPostingId, decimal? OpenAmount,
    string Description, string? Reason, string? Reference, string Status, Guid? ReversalOfId, Guid? ReversedByEntryId, bool IsSystemGenerated,
    bool HasAttachment, string? AttachmentFileName, Guid? CreatedBy, Guid? ApprovedBy, DateTime? ApprovedAtUtc, string? RejectReason, string Sentence);

/// <summary>The register (`format=csv` for the export). Paged (0-based) when <see cref="Page"/> is given.</summary>
public sealed record GetEntriesQuery(
    string? Template, string? Status, Guid? FundId, DateOnly? From, DateOnly? To, int? Page, int? PageSize, bool Export = false)
    : IQuery<IReadOnlyList<EntryItem>>;

public sealed record GetEntryQuery(Guid Id) : IQuery<EntryItem>;

/// <summary>SR-6.8: an approved WeOwe (<c>weOwe</c>) or OwedToUs (<c>owedToUs</c>) entry with something still open.</summary>
public sealed record OpenAmountItem(
    Guid EntryId, string Number, string Template, DateOnly Date, Guid? PartySupplierId, string PartyName, decimal Amount, decimal OpenAmount,
    Guid FundId, string FundNameAr, string Description, Guid? PayrollPostingId, Guid? LoanId);

public sealed record GetOpenAmountsQuery(string Side, Guid? FundId) : IQuery<IReadOnlyList<OpenAmountItem>>;

public sealed record UploadEntryAttachmentCommand(Guid Id, byte[] Content, string FileName) : ICommand;

public sealed record RemoveEntryAttachmentCommand(Guid Id) : ICommand;

public sealed record EntryAttachmentFile(string FileName, string ContentType, string FullPath);

public sealed record GetEntryAttachmentQuery(Guid Id) : IQuery<EntryAttachmentFile>;

/// <summary>§3.3 / D-R2-3: the write-off of a loan's remaining balance - an E5 entry created Pending, approved by another
/// person (always - A3). The optional attachment travels with the request (D-4).</summary>
public sealed record RequestLoanWriteOffCommand(Guid LoanId, string Reason, byte[]? Attachment, string? AttachmentFileName) : ICommand<Guid>;
