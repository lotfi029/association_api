using Finance.Domain.Enums;
using Finance.Domain.Errors;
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

    public static Result<SimpleEntry> Create(
        string number, EntryTemplate template, DateOnly date, decimal amount, EntryPlace fromPlace, EntryPlace toPlace,
        Guid? fromCategoryId, Guid? toCategoryId, Guid? partySupplierId, string? partyText, Guid fundId,
        Guid? relatedTransactionId, Guid? sourceEntryId, Guid? loanId, string description, string? reason, string? reference,
        Guid? createdBy, bool isSystemGenerated = false, Guid? payrollPostingId = null)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        var entry = new SimpleEntry
        {
            Number = number,
            Template = template,
            Status = EntryStatus.Draft,
            CreatedBy = createdBy,
            IsSystemGenerated = isSystemGenerated,
            PayrollPostingId = payrollPostingId,
        };
        Result setResult2 = entry.Set(date, amount, fromPlace, toPlace, fromCategoryId, toCategoryId, partySupplierId, partyText, fundId,
            relatedTransactionId, sourceEntryId, loanId, description, reason, reference);
        if (setResult2.IsFailure)
        {
            return setResult2.Error;
        }

        return entry;
    }

    /// <summary>The mirror of an approved entry - From/To swapped, Pending, created by the reverser.</summary>
    public static Result<SimpleEntry> MirrorOf(string number, SimpleEntry original, DateOnly date, string reason, Guid createdBy, DateTime nowUtc)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Result<SimpleEntry> created = Create(
            number, original.Template, date, original.Amount, original.ToPlace, original.FromPlace, original.ToCategoryId,
            original.FromCategoryId, original.PartySupplierId, original.PartyText, original.FundId, original.RelatedTransactionId,
            original.SourceEntryId, original.LoanId, original.Description, reason, original.Number, createdBy);
        if (created.IsFailure)
        {
            return created;
        }

        SimpleEntry mirror = created.Value!;
        mirror.ReversalOfId = original.Id;
        mirror.Status = EntryStatus.Pending;
        mirror.SubmittedBy = createdBy;
        mirror.SubmittedAtUtc = nowUtc;
        return mirror;
    }

    public Result UpdateDraft(
        DateOnly date, decimal amount, EntryPlace fromPlace, EntryPlace toPlace, Guid? fromCategoryId, Guid? toCategoryId,
        Guid? partySupplierId, string? partyText, Guid fundId, Guid? relatedTransactionId, Guid? sourceEntryId, string description,
        string? reason, string? reference)
    {
        Result ensureDraftResult3 = EnsureDraft();
        if (ensureDraftResult3.IsFailure)
        {
            return ensureDraftResult3.Error;
        }

        Result setResult = Set(date, amount, fromPlace, toPlace, fromCategoryId, toCategoryId, partySupplierId, partyText, fundId,
            relatedTransactionId, sourceEntryId, LoanId, description, reason, reference);
        if (setResult.IsFailure)
        {
            return setResult.Error;
        }

        return Result.Success();
    }

    private Result Set(
        DateOnly date, decimal amount, EntryPlace fromPlace, EntryPlace toPlace, Guid? fromCategoryId, Guid? toCategoryId,
        Guid? partySupplierId, string? partyText, Guid fundId, Guid? relatedTransactionId, Guid? sourceEntryId, Guid? loanId,
        string description, string? reason, string? reference)
    {
        if (DomainErrors.Blank(description))
        {
            return DomainErrors.NameRequired;
        }

        if (amount <= 0 || amount > MaxAmount)
        {
            return DomainErrors.ValueOutOfRange;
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

    public Result Submit(Guid employeeId, DateTime nowUtc)
    {
        Result expectResult4 = Expect(EntryStatus.Draft);
        if (expectResult4.IsFailure)
        {
            return expectResult4.Error;
        }

        Status = EntryStatus.Pending;
        SubmittedBy = employeeId;
        SubmittedAtUtc = nowUtc;

        return Result.Success();
    }

    /// <summary>Pending → Approved. The open amount starts at the full amount on a WeOwe / OwedToUs entry.</summary>
    public Result Approve(Guid? employeeId, DateTime nowUtc)
    {
        Result expectResult3 = Expect(EntryStatus.Pending);
        if (expectResult3.IsFailure)
        {
            return expectResult3.Error;
        }

        Status = EntryStatus.Approved;
        ApprovedBy = employeeId;
        ApprovedAtUtc = nowUtc;
        OpenAmount = CarriesOpenAmount && ReversalOfId is null ? Amount : null;

        return Result.Success();
    }

    public Result Reject(Guid employeeId, DateTime nowUtc, string reason)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Result expectResult2 = Expect(EntryStatus.Pending);
        if (expectResult2.IsFailure)
        {
            return expectResult2.Error;
        }

        Status = EntryStatus.Rejected;
        RejectedBy = employeeId;
        RejectedAtUtc = nowUtc;
        RejectReason = reason;

        return Result.Success();
    }

    public Result Cancel(Guid? employeeId, DateTime nowUtc)
    {
        if (Status is not (EntryStatus.Draft or EntryStatus.Pending))
        {
            return EntryErrors.InvalidTransition;
        }

        Status = EntryStatus.Cancelled;
        CancelledBy = employeeId;
        CancelledAtUtc = nowUtc;

        return Result.Success();
    }

    /// <summary>The original of an approved mirror (or a payroll system entry, D-20): Approved → Reversed.</summary>
    public Result MarkReversed(Guid? mirrorId)
    {
        Result expectResult = Expect(EntryStatus.Approved);
        if (expectResult.IsFailure)
        {
            return expectResult.Error;
        }

        if (OpenAmount is decimal open && open != Amount)
        {
            return EntryErrors.HasSettlements;
        }

        Status = EntryStatus.Reversed;
        ReversedByEntryId = mirrorId;
        OpenAmount = OpenAmount is null ? null : 0;

        return Result.Success();
    }

    /// <summary>An approved settling document lowers the open amount; its reversal raises it again.</summary>
    public Result Settle(decimal amount)
    {
        if (Status != EntryStatus.Approved || OpenAmount is not decimal open || amount <= 0 || amount > open)
        {
            return EntryErrors.OverSettled;
        }

        OpenAmount = open - amount;

        return Result.Success();
    }

    public Result Unsettle(decimal amount)
    {
        if (OpenAmount is not decimal open || amount <= 0 || open + amount > Amount)
        {
            return EntryErrors.OverSettled;
        }

        OpenAmount = open + amount;

        return Result.Success();
    }

    /// <summary>E5 on a non-loan entry: the forgiven part of an OwedToUs source entry leaves its open amount.</summary>
    public Result Forgive(decimal amount) => Settle(amount);

    private Result EnsureDraft() => Expect(EntryStatus.Draft);

    private Result Expect(EntryStatus status)
    {
        if (Status != status)
        {
            return EntryErrors.InvalidTransition;
        }

        return Result.Success();
    }
}
