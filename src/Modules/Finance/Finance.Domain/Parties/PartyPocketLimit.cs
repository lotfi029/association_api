using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Parties;

/// <summary>
/// PTY decision 13 - the optional spending limit of one sponsorship pocket, table <c>fin.PartyPocketLimits</c>. No row = no
/// limit (all the sponsor's money in that fund may be drawn). Clearing removes the row - a configuration row, like an
/// override reset (a recorded BR-007 exception; the audit log keeps it).
/// </summary>
internal sealed class PartyPocketLimit : Entity, IAuditable
{
    public const decimal MaxLimit = 10_000_000m;

    private PartyPocketLimit()
    {
    }

    public Guid PartyAccountId { get; private set; }
    public Guid FundId { get; private set; }
    public Guid SponsorshipId { get; private set; }
    public decimal SpendLimit { get; private set; }

    public static Result<PartyPocketLimit> Create(Guid partyAccountId, Guid fundId, Guid sponsorshipId, decimal spendLimit)
    {
        if (partyAccountId == Guid.Empty || fundId == Guid.Empty || sponsorshipId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (spendLimit <= 0 || spendLimit > MaxLimit)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new PartyPocketLimit
        {
            PartyAccountId = partyAccountId,
            FundId = fundId,
            SponsorshipId = sponsorshipId,
            SpendLimit = decimal.Round(spendLimit, 2),
        };
    }

    public Result SetLimit(decimal spendLimit)
    {
        if (spendLimit <= 0 || spendLimit > MaxLimit)
        {
            return DomainErrors.ValueOutOfRange;
        }

        SpendLimit = decimal.Round(spendLimit, 2);
        Touch();
        return Result.Success();
    }
}
