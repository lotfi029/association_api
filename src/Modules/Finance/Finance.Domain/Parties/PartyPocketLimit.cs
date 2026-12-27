using SharedKernel;

namespace Finance.Domain.Parties;

/// <summary>
/// Table <c>fin.PartyPocketLimits</c>: the spending limit of one sponsorship pocket.
/// Retired with the party accounts (association_docs#225) - properties only, kept so the table stays mapped (BR-007). The app no longer writes it; the
/// EF configuration is unchanged.
/// </summary>
internal sealed class PartyPocketLimit : Entity, IAuditable
{
    private PartyPocketLimit()
    {
    }

    public Guid PartyAccountId { get; private set; }
    public Guid FundId { get; private set; }
    public Guid SponsorshipId { get; private set; }
    public decimal SpendLimit { get; private set; }
}
