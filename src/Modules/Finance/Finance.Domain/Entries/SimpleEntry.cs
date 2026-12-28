using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Entries;

/// <summary>
/// Rev. 2 table 10 - «التسويات البسيطة»: one amount moved from a place to a place, never cash.
/// Retired with the simple entries (association_docs#224) - properties only, kept so the table stays mapped (BR-007). The app no longer writes it; the
/// EF configuration is unchanged.
/// </summary>
internal sealed class SimpleEntry : Entity, IAuditable
{
    private SimpleEntry()
    {
    }

    public string Number { get; private set; } = null!;
    public EntryTemplate Template { get; private set; }
    public DateOnly Date { get; private set; }
    public decimal Amount { get; private set; }
    public EntryPlace FromPlace { get; private set; }
    public EntryPlace ToPlace { get; private set; }
    public Guid? FromCategoryId { get; private set; }
    public Guid? ToCategoryId { get; private set; }
    public Guid? PartySupplierId { get; private set; }
    public string? PartyText { get; private set; }
    public Guid FundId { get; private set; }
    public Guid? RelatedTransactionId { get; private set; }
    public Guid? SourceEntryId { get; private set; }
    public Guid? LoanId { get; private set; }
    public Guid? PayrollPostingId { get; private set; }
    public decimal? OpenAmount { get; private set; }
    public string Description { get; private set; } = null!;
    public string? Reason { get; private set; }
    public string? Reference { get; private set; }
    public string? AttachmentPath { get; private set; }
    public string? AttachmentFileName { get; private set; }
    public string? AttachmentContentType { get; private set; }
    public EntryStatus Status { get; private set; }
    public Guid? ReversalOfId { get; private set; }
    public Guid? ReversedByEntryId { get; private set; }
    public bool IsSystemGenerated { get; private set; }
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
}
