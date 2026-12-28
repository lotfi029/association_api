using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

/// <summary>association_docs#138: does the fund cover what this need or this sponsorship order is about to send? A warning only.
/// <see cref="Amount"/> is the saved record's own, null for a caller who may not see that record's money. <see cref="Balance"/>,
/// <see cref="Waiting"/> and <see cref="Missing"/> are Finance's: null (never 0) for a caller who may not see the fund's money, who
/// gets only <see cref="Enough"/>.</summary>
public sealed record RecordFundCheck(
    Guid FundId, string FundNameAr, bool IsActive, decimal? Amount, decimal? Balance, decimal? Waiting, decimal? Missing, bool Enough);

/// <summary>What the user accepted when Finance answered 409 <c>Finance.FundShort</c> to a press of this module; Finance's own
/// <c>FundConsent</c>, passed on unread (a contracts project never references another's).</summary>
public sealed record ShortFundAnswer(decimal Missing, bool FromGeneral, bool GeneralBelowZero = false);

/// <summary><c>GET /api/needs/{id}/fund-check</c>: null (204) unless it is a Draft money need with an amount and a known fund.</summary>
public sealed record GetNeedFundCheckQuery(Guid NeedId) : IQuery<RecordFundCheck?>;

/// <summary><c>GET /api/spn/orders/{id}/fund-check</c>: null (204) for a goods order, a cancelled one, and one whose expense no longer
/// waits in Finance.</summary>
public sealed record GetSpnOrderFundCheckQuery(Guid Id) : IQuery<RecordFundCheck?>;
