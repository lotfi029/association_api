using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Parties;

/// <summary>
/// PTY - «حساب الطرف», table <c>fin.PartyAccounts</c>. The fund says where money is; the party account says whose money it
/// is. One row per sponsor (a donor supplier), per family, and exactly one for the Association (<see cref="PartyId"/> null).
/// Opened lazily (<c>PartyAccounts.EnsureAsync</c>); never deleted (BR-007) - Closed at zero balance. Vendors never get one.
/// </summary>
internal sealed class PartyAccount : Entity, IAuditable
{
    public const string NumberPrefix = "PTY";

    private PartyAccount()
    {
    }

    private PartyAccount(string number, PartyType partyType, Guid? partyId, Guid freeFundId)
    {
        Number = number;
        PartyType = partyType;
        PartyId = partyId;
        FreeFundId = freeFundId;
        Status = PartyStatus.Active;
    }

    public string Number { get; private set; } = null!;
    public PartyType PartyType { get; private set; }
    public Guid? PartyId { get; private set; }
    public PartyStatus Status { get; private set; }

    /// <summary>The fund of the sponsor's free pocket «رصيد حر» (untied donations); default the General fund.</summary>
    public Guid FreeFundId { get; private set; }

    public static Result<PartyAccount> Create(string number, PartyType partyType, Guid? partyId, Guid freeFundId)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (!Enum.IsDefined(partyType))
        {
            return DomainErrors.ValueInvalid;
        }

        bool isAssociation = partyType == PartyType.Association;
        bool hasParty = partyId is not null;
        if (isAssociation == hasParty || partyId == Guid.Empty || freeFundId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new PartyAccount(number, partyType, partyId, freeFundId);
    }

    public Result SetFreeFund(Guid fundId)
    {
        if (fundId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (PartyType != PartyType.Sponsor)
        {
            return PartyErrors.NotSponsor;
        }

        FreeFundId = fundId;
        Touch();
        return Result.Success();
    }

    /// <summary>The caller checked the balance is zero.</summary>
    public Result Close()
    {
        if (PartyType == PartyType.Association)
        {
            return PartyErrors.AssociationCannotClose;
        }

        if (Status == PartyStatus.Closed)
        {
            return PartyErrors.AccountClosed;
        }

        Status = PartyStatus.Closed;
        Touch();
        return Result.Success();
    }

    public Result Reopen()
    {
        if (Status == PartyStatus.Active)
        {
            return Result.Success();
        }

        Status = PartyStatus.Active;
        Touch();
        return Result.Success();
    }
}
