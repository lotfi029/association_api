namespace Finance.Domain.Parties;

/// <summary>
/// Table <c>fin.TransactionPartyLines</c>: the parties a system Draft planned to name.
/// Retired with the party accounts (association_docs#225) - properties only, kept so the table stays mapped (BR-007). The app no longer writes it; the
/// EF configuration is unchanged.
/// </summary>
internal sealed class TransactionPartyLine
{
    private TransactionPartyLine()
    {
    }

    public Guid Id { get; private set; }
    public Guid TransactionId { get; private set; }
    public PartyType PartyType { get; private set; }
    public Guid? PartyId { get; private set; }
    public Guid FundId { get; private set; }
    public Guid? SponsorshipId { get; private set; }
    public PartyDirection Direction { get; private set; }
    public decimal Amount { get; private set; }
    public PartyLedgerKind Kind { get; private set; }
    public PartyType? ForPartyType { get; private set; }
    public Guid? ForPartyId { get; private set; }
    public Guid? OrderId { get; private set; }
    public Guid? OrderLineId { get; private set; }
}
