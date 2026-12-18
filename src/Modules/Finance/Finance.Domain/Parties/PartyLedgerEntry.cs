using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Parties;

/// <summary>
/// PTY - «حركات الطرف», table <c>fin.PartyLedger</c>. <b>Insert-only</b> (REVOKE + row trigger + no-truncate trigger, the
/// <c>MoneyLedger</c> shape). Staged only by <c>PartyLedgerWriter</c>, right after <c>MoneyLedgerEngine.PostAsync</c> in the
/// same transaction, so cash and party can never disagree. A pocket is (<see cref="PartyAccountId"/>, <see cref="FundId"/>,
/// <see cref="SponsorshipId"/>); its balance is Σ In − Σ Out. Per fund, Σ MoneyLedger = Σ sponsor + association rows
/// (families are outside - <c>fin_party_check.sql</c>).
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

    /// <summary>The signed effect on the pocket: + In, − Out.</summary>
    public decimal Signed => Direction == PartyDirection.In ? Amount : -Amount;

    public static Result<PartyLedgerEntry> Record(
        Guid partyAccountId, Guid fundId, Guid? sponsorshipId, PartyDirection direction, decimal amount, DateOnly date,
        PartyLedgerKind kind, Guid? transactionId, Guid? orderId, Guid? forPartyAccountId, Guid? moveId, Guid? postedBy,
        DateTime postedAtUtc)
    {
        if (partyAccountId == Guid.Empty || fundId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (amount <= 0 || !Enum.IsDefined(direction) || !Enum.IsDefined(kind))
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new PartyLedgerEntry
        {
            Id = Guid.CreateVersion7(),
            PartyAccountId = partyAccountId,
            FundId = fundId,
            SponsorshipId = sponsorshipId,
            Direction = direction,
            Amount = amount,
            Date = date,
            Kind = kind,
            TransactionId = transactionId,
            OrderId = orderId,
            ForPartyAccountId = forPartyAccountId,
            MoveId = moveId,
            PostedByEmployeeId = postedBy,
            PostedAtUtc = postedAtUtc,
        };
    }
}
