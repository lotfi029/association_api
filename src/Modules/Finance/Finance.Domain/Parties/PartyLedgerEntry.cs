namespace Finance.Domain.Parties;

/// <summary>
/// Table <c>fin.PartyLedger</c>, insert-only: what each party gave and received.
/// Retired with the party accounts (association_docs#225) - properties only, kept so the table stays mapped (BR-007). The app no longer writes it and reads it only before a family is deleted or a
/// sponsor's type changes; the
/// EF configuration is unchanged.
/// </summary>
internal sealed class PartyLedgerEntry
{
    private PartyLedgerEntry()
    {
    }

    public Guid Id { get; private set; }
    public Guid PartyAccountId { get; private set; }
    public Guid FundId { get; private set; }
    public Guid? SponsorshipId { get; private set; }
    public PartyDirection Direction { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly Date { get; private set; }
    public PartyLedgerKind Kind { get; private set; }
    public Guid? TransactionId { get; private set; }
    public Guid? OrderId { get; private set; }
    public Guid? ForPartyAccountId { get; private set; }
    public Guid? MoveId { get; private set; }
    public Guid? PostedByEmployeeId { get; private set; }
    public DateTime PostedAtUtc { get; private set; }
}
