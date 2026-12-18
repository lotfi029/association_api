using BuildingBlocks.Messaging;

namespace Finance.Contracts.Parties;

/// <summary>PTY decision 13: set (or, with a null <see cref="SpendLimit"/>, remove) a sponsorship pocket's spending cap.
/// With no cap the sponsor's money in the fund may all be spent on that sponsorship.</summary>
public sealed record SetPocketLimitCommand(Guid PartyAccountId, Guid FundId, Guid SponsorshipId, decimal? SpendLimit) : ICommand;

/// <summary>PTY phase 4 - «نقل بين الجيوب»: move a sponsor's money from one of his pockets to another (a null sponsorship =
/// the free pocket «رصيد حر»). Same fund = two party rows; across funds = one transfer between the two funds' accounts
/// (given, else each fund's first active account) whose party rows are the move. No reason is asked (owner decision).</summary>
public sealed record MovePocketCommand(
    Guid PartyAccountId, Guid FromFundId, Guid? FromSponsorshipId, Guid ToFundId, Guid? ToSponsorshipId, decimal Amount,
    DateOnly? Date, Guid? FromAccountId, Guid? ToAccountId) : ICommand<PocketMoveResult>;

/// <summary>The move's id, the transfer made for a cross-fund move, and both pockets' new balances.</summary>
public sealed record PocketMoveResult(Guid MoveId, Guid? TransferId, string? TransferNumber, decimal FromBalance, decimal ToBalance);

/// <summary>PTY phase 4: change the fund of a sponsor's free pocket - only while the free pocket in the current fund is zero.</summary>
public sealed record SetFreeFundCommand(Guid PartyAccountId, Guid FundId) : ICommand;

/// <summary>PTY phase 4: close a party account - only when every pocket is zero (BR-007: never deleted).</summary>
public sealed record ClosePartyAccountCommand(Guid PartyAccountId) : ICommand;
