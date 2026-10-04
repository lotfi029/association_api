using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Entries;

/// <summary>
/// Rev. 2 table 10 - «التسويات البسيطة» (SR-6). One amount moves <b>from</b> a place <b>to</b> a place - there is no
/// debit and credit, so an entry can never be unbalanced, and cash and bank are never a place. <b>An entry never writes
/// <c>MoneyLedger</c></b> (K-2): only a cash document does.
/// <para>
/// <see cref="OpenAmount"/> exists only on an approved WeOwe (from) or OwedToUs (to) entry: it starts at
/// <see cref="Amount"/> and is lowered by approved settling documents (an Expense / Income with <c>SettlesEntryId</c>);
/// their reversal restores it. CHECK <c>OpenAmount BETWEEN 0 AND Amount</c>.
/// </para>
/// <para>A correction is a mirror entry (<see cref="ReversalOfId"/>), Pending until approved; then the original becomes
/// <see cref="EntryStatus.Reversed"/>. Payroll's system entries (E7) are reversed by the posting directly (D-20).</para>
/// </summary>
internal sealed class SimpleEntry : Entity, IAuditable
{
    public const decimal MaxAmount = 100_000_000m;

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

    /// <summary>The side of the open amount this entry carries, if any.</summary>
    public bool CarriesOpenAmount => FromPlace == EntryPlace.WeOwe || ToPlace == EntryPlace.OwedToUs;

    public static SimpleEntry Create(
        string number, EntryTemplate template, DateOnly date, decimal amount, EntryPlace fromPlace, EntryPlace toPlace,
        Guid? fromCategoryId, Guid? toCategoryId, Guid? partySupplierId, string? partyText, Guid fundId,
        Guid? relatedTransactionId, Guid? sourceEntryId, Guid? loanId, string description, string? reason, string? reference,
        Guid? createdBy, bool isSystemGenerated = false, Guid? payrollPostingId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        var entry = new SimpleEntry
        {
            Number = number,
            Template = template,
            Status = EntryStatus.Draft,
            CreatedBy = createdBy,
            IsSystemGenerated = isSystemGenerated,
            PayrollPostingId = payrollPostingId,
        };
        entry.Set(date, amount, fromPlace, toPlace, fromCategoryId, toCategoryId, partySupplierId, partyText, fundId,
            relatedTransactionId, sourceEntryId, loanId, description, reason, reference);
        return entry;
    }

    /// <summary>The mirror of an approved entry - From/To swapped, Pending, created by the reverser.</summary>
    public static SimpleEntry MirrorOf(string number, SimpleEntry original, DateOnly date, string reason, Guid createdBy, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        SimpleEntry mirror = Create(
            number, original.Template, date, original.Amount, original.ToPlace, original.FromPlace, original.ToCategoryId,
            original.FromCategoryId, original.PartySupplierId, original.PartyText, original.FundId, original.RelatedTransactionId,
            original.SourceEntryId, original.LoanId, original.Description, reason, original.Number, createdBy);
        mirror.ReversalOfId = original.Id;
        mirror.Status = EntryStatus.Pending;
        mirror.SubmittedBy = createdBy;
        mirror.SubmittedAtUtc = nowUtc;
        return mirror;
    }

    public void UpdateDraft(
        DateOnly date, decimal amount, EntryPlace fromPlace, EntryPlace toPlace, Guid? fromCategoryId, Guid? toCategoryId,
        Guid? partySupplierId, string? partyText, Guid fundId, Guid? relatedTransactionId, Guid? sourceEntryId, string description,
        string? reason, string? reference)
    {
        EnsureDraft();
        Set(date, amount, fromPlace, toPlace, fromCategoryId, toCategoryId, partySupplierId, partyText, fundId,
            relatedTransactionId, sourceEntryId, LoanId, description, reason, reference);
    }

    private void Set(
        DateOnly date, decimal amount, EntryPlace fromPlace, EntryPlace toPlace, Guid? fromCategoryId, Guid? toCategoryId,
        Guid? partySupplierId, string? partyText, Guid fundId, Guid? relatedTransactionId, Guid? sourceEntryId, Guid? loanId,
        string description, string? reason, string? reference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        if (amount <= 0 || amount > MaxAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "An amount is between 0 and 100,000,000.");
        }

        Date = date;
        Amount = amount;
        FromPlace = fromPlace;
        ToPlace = toPlace;
        FromCategoryId = fromCategoryId;
        ToCategoryId = toCategoryId;
        PartySupplierId = partySupplierId;
        PartyText = partyText;
        FundId = fundId;
        RelatedTransactionId = relatedTransactionId;
        SourceEntryId = sourceEntryId;
        LoanId = loanId;
        Description = description;
        Reason = reason;
        Reference = reference;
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

    public void Submit(Guid employeeId, DateTime nowUtc)
    {
        Expect(EntryStatus.Draft);
        Status = EntryStatus.Pending;
        SubmittedBy = employeeId;
        SubmittedAtUtc = nowUtc;
    }

    /// <summary>Pending → Approved. The open amount starts at the full amount on a WeOwe / OwedToUs entry.</summary>
    public void Approve(Guid? employeeId, DateTime nowUtc)
    {
        Expect(EntryStatus.Pending);
        Status = EntryStatus.Approved;
        ApprovedBy = employeeId;
        ApprovedAtUtc = nowUtc;
        OpenAmount = CarriesOpenAmount && ReversalOfId is null ? Amount : null;
    }

    public void Reject(Guid employeeId, DateTime nowUtc, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Expect(EntryStatus.Pending);
        Status = EntryStatus.Rejected;
        RejectedBy = employeeId;
        RejectedAtUtc = nowUtc;
        RejectReason = reason;
    }

    public void Cancel(Guid? employeeId, DateTime nowUtc)
    {
        if (Status is not (EntryStatus.Draft or EntryStatus.Pending))
        {
            throw new InvalidOperationException("Only a Draft or Pending entry can be cancelled.");
        }

        Status = EntryStatus.Cancelled;
        CancelledBy = employeeId;
        CancelledAtUtc = nowUtc;
    }

    /// <summary>The original of an approved mirror (or a payroll system entry, D-20): Approved → Reversed.</summary>
    public void MarkReversed(Guid? mirrorId)
    {
        Expect(EntryStatus.Approved);
        if (OpenAmount is decimal open && open != Amount)
        {
            throw new InvalidOperationException("An entry with settlements cannot be reversed.");
        }

        Status = EntryStatus.Reversed;
        ReversedByEntryId = mirrorId;
        OpenAmount = OpenAmount is null ? null : 0;
    }

    /// <summary>An approved settling document lowers the open amount; its reversal raises it again.</summary>
    public void Settle(decimal amount)
    {
        if (Status != EntryStatus.Approved || OpenAmount is not decimal open || amount <= 0 || amount > open)
        {
            throw new InvalidOperationException("A settlement is positive and not above the open amount of an approved entry.");
        }

        OpenAmount = open - amount;
    }

    public void Unsettle(decimal amount)
    {
        if (OpenAmount is not decimal open || amount <= 0 || open + amount > Amount)
        {
            throw new InvalidOperationException("A settlement reversal cannot raise the open amount above the amount.");
        }

        OpenAmount = open + amount;
    }

    /// <summary>E5 on a non-loan entry: the forgiven part of an OwedToUs source entry leaves its open amount.</summary>
    public void Forgive(decimal amount) => Settle(amount);

    private void EnsureDraft() => Expect(EntryStatus.Draft);

    private void Expect(EntryStatus status)
    {
        if (Status != status)
        {
            throw new InvalidOperationException($"Expected entry status {status}, found {Status}.");
        }
    }
}
