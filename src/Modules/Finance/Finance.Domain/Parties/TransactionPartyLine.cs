using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Parties;

/// <summary>
/// PTY - the planned attribution of a system Draft, table <c>fin.TransactionPartyLines</c>. Written when the SPN inbox
/// handlers record a Draft, copied into <c>fin.PartyLedger</c> by <c>PartyLedgerWriter</c> when the document posts. The party
/// is named by (<see cref="PartyType"/>, <see cref="PartyId"/>) so its account can be opened at posting. Feeds «بانتظار
/// الترحيل» on statements.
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

    public static Result<TransactionPartyLine> Create(
        Guid transactionId, PartyType partyType, Guid? partyId, Guid fundId, Guid? sponsorshipId, PartyDirection direction,
        decimal amount, PartyLedgerKind kind, PartyType? forPartyType, Guid? forPartyId, Guid? orderId, Guid? orderLineId)
    {
        bool isAssociation = partyType == PartyType.Association;
        bool hasParty = partyId is not null;
        if (transactionId == Guid.Empty || fundId == Guid.Empty || isAssociation == hasParty)
        {
            return DomainErrors.IdRequired;
        }

        if (amount <= 0 || !Enum.IsDefined(partyType) || !Enum.IsDefined(direction) || !Enum.IsDefined(kind))
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new TransactionPartyLine
        {
            Id = Guid.CreateVersion7(),
            TransactionId = transactionId,
            PartyType = partyType,
            PartyId = partyId,
            FundId = fundId,
            SponsorshipId = sponsorshipId,
            Direction = direction,
            Amount = amount,
            Kind = kind,
            ForPartyType = forPartyType,
            ForPartyId = forPartyId,
            OrderId = orderId,
            OrderLineId = orderLineId,
        };
    }
}
