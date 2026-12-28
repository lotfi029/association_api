using SharedKernel;

namespace Finance.Domain.Parties;

/// <summary>
/// Table <c>fin.PartyAccounts</c>: whose money it was - one row per sponsor, per family, and one for the association.
/// Retired with the party accounts (association_docs#225) - properties only, kept so the table stays mapped (BR-007). The app no longer writes it; the
/// EF configuration is unchanged.
/// </summary>
internal sealed class PartyAccount : Entity, IAuditable
{
    private PartyAccount()
    {
    }

    public string Number { get; private set; } = null!;
    public PartyType PartyType { get; private set; }
    public Guid? PartyId { get; private set; }
    public PartyStatus Status { get; private set; }
    public Guid FreeFundId { get; private set; }
}
