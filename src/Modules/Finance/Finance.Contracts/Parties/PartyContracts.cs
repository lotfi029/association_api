using BuildingBlocks.Messaging;

namespace Finance.Contracts.Parties;

/// <summary>PTY decision 13: set (or, with a null <see cref="SpendLimit"/>, remove) a sponsorship pocket's spending cap.
/// With no cap the sponsor's money in the fund may all be spent on that sponsorship.</summary>
public sealed record SetPocketLimitCommand(Guid PartyAccountId, Guid FundId, Guid SponsorshipId, decimal? SpendLimit) : ICommand;
