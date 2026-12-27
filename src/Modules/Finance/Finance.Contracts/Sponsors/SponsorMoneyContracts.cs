using BuildingBlocks.Messaging;

namespace Finance.Contracts.Sponsors;

/// <summary>What a sponsor paid in, and what the programs they paid into spent (association_docs#223).</summary>
public sealed record GetSponsorMoneyQuery(Guid SupplierId) : IQuery<SponsorMoney>;

/// <summary><see cref="PaidIn"/>: every posted receipt that names the sponsor, less the reversed ones. <see cref="Waiting"/>: receipts not
/// posted yet. Every amount is null, never 0, for a caller who may not see money.</summary>
public sealed record SponsorMoney(
    Guid SupplierId, decimal? PaidIn, decimal? Waiting, DateOnly? LastPaidOn, IReadOnlyList<SponsorFundMoney> Funds);

/// <summary>One fund the sponsor paid into. <see cref="IsProgram"/>: a sponsorship program's pocket; its
/// <see cref="ProgramSpent"/> is all the program spent, from the money of everyone who pays into it. Null for any other fund.</summary>
public sealed record SponsorFundMoney(
    Guid FundId, string Code, string NameAr, bool IsProgram, bool IsActive, decimal? PaidIn, decimal? ProgramSpent);
