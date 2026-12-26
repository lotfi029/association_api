namespace Finance.Contracts.Funds;

/// <summary>association_docs#138: the one way another module reads a fund's balance - what the fund has, what already waits to
/// leave it, and whether the money the module is about to send fits. A warning only: nothing is locked or refused.
/// <para><b>Who sees figures is decided here, not by the caller</b>: only someone with <c>Finance.Transactions.View</c> whose funds
/// include this one gets <see cref="FundCheck.Balance"/>, <see cref="FundCheck.Waiting"/> and <see cref="FundCheck.Missing"/>;
/// everyone else gets null (never 0) and <see cref="FundCheck.Enough"/>, which is org-wide by design.</para>
/// <para><b>Never pass an amount that came from the request</b>: someone who may not see the balance could find it by trying
/// amounts. The amount is the saved record's.</para></summary>
public interface IFundCheckReader
{
    /// <summary>One answer per request, in the same order; a fund that doesn't exist has none. A fixed number of queries whatever
    /// the number of requests.</summary>
    Task<IReadOnlyList<FundCheck>> CheckAsync(IReadOnlyCollection<FundCheckRequest> requests, CancellationToken ct = default);
}

/// <summary><paramref name="Amount"/>: what the record is about to send from the fund. <paramref name="SourceId"/>: the need or the
/// sponsorship order it is for - its own part of the documents already waiting is left out of the waiting money, because
/// <paramref name="Amount"/> is that same money. Null when no waiting document holds the amount (a purchase order: its receipts'
/// expenses are for goods already received, the amount is for the rest).</summary>
public sealed record FundCheckRequest(Guid FundId, decimal Amount, Guid? SourceId = null);

/// <summary><c>Waiting</c>: what the Draft and pending documents will take out of the fund when they are posted - expenses,
/// transfers to another fund, adjustments that take money out, and reversals of money that came in (an income, an adjustment, a
/// transfer from another fund). Money that waits to come in is never set against it. <c>Missing</c> =
/// max(0, amount − (balance − waiting)); <c>Enough</c> = nothing is missing. The three figures are null for a caller who may not see
/// them.</summary>
public sealed record FundCheck(
    Guid FundId, string FundNameAr, bool IsActive, decimal? Balance, decimal? Waiting, decimal? Missing, bool Enough);
