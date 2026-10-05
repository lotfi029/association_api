using Finance.Domain.Enums;

namespace Finance.Domain.Contacts;

/// <summary>
/// Rev. 2 table 9 - «سجل التواصل». One contact with a borrower (or, once rev. 1 S-15 is built, a sponsor): why, what
/// came of it, and when to follow up. Insert-only: no update or delete endpoint, and the migration adds the same
/// row + truncate triggers as <c>TransactionStatusHistory</c> (D-3). Not an <c>Entity</c> (no <c>IsActive</c>, no
/// <c>xmin</c> - nothing ever updates a row).
/// </summary>
internal sealed class ContactLog
{
    private ContactLog()
    {
    }

    public Guid Id { get; private set; }
    public ContactPartyType PartyType { get; private set; }
    public Guid PartyId { get; private set; }
    public Guid? SponsorshipId { get; private set; }
    public Guid? LoanId { get; private set; }
    public ContactReason Reason { get; private set; }
    public ContactOutcome Outcome { get; private set; }
    public DateOnly? FollowUpOn { get; private set; }
    public string? Note { get; private set; }
    public Guid ContactedBy { get; private set; }
    public DateTime ContactedAtUtc { get; private set; }

    public static ContactLog ForLoan(
        Guid borrowerId, Guid loanId, ContactReason reason, ContactOutcome outcome, DateOnly? followUpOn, string? note,
        Guid contactedBy, DateTime nowUtc) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            PartyType = ContactPartyType.Borrower,
            PartyId = borrowerId,
            LoanId = loanId,
            Reason = reason,
            Outcome = outcome,
            FollowUpOn = followUpOn,
            Note = note,
            ContactedBy = contactedBy,
            ContactedAtUtc = nowUtc,
        };
}
