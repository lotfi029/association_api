using BuildingBlocks.Messaging;

namespace Finance.Contracts.Families;

/// <summary><c>GET /api/finance/families/{familyId}/payments</c>: the documents that name one family and what it received. Readable
/// with Finance.Transactions.View OR Beneficiaries.Sponsorships.View; without the first, no fund scope applies and every amount
/// is null, never zero. <see cref="From"/> and <see cref="To"/> are inclusive document dates; null = no limit. Optional 0-based
/// paging, the total in <c>X-Total-Count</c>. A merged family answers as its survivor.</summary>
public sealed record GetFamilyPaymentsQuery(Guid FamilyId, DateOnly? From, DateOnly? To, int? Page, int? PageSize) : IQuery<FamilyPayments>;

/// <summary>
/// <see cref="FamilyId"/> is the surviving family. <see cref="Received"/> = the aid: posted documents of the period, not reversed,
/// loans left out - the same figure as «ما صُرف للأسر». <see cref="Loans"/> = the same for loan payouts, kept apart because a loan
/// is paid back. Both cover the whole period, not the page. <see cref="LastMovementOn"/> is the latest posted, not reversed
/// document (aid or loan) at any date; null when there is none.
/// </summary>
public sealed record FamilyPayments(
    Guid FamilyId, DateOnly? From, DateOnly? To, decimal? Received, decimal? Loans, DateOnly? LastMovementOn,
    IReadOnlyList<FamilyPaymentItem> Items);

/// <summary>One document, once per family, newest first. <see cref="Source"/> is a <see cref="FamilyPaymentSources"/> name.
/// <see cref="Amount"/> is the family's own amount (its share of an order for many families). <see cref="Status"/> is the
/// document's status name; a reversed document stays <c>Approved</c> with <see cref="IsReversed"/> true. <see cref="Counted"/>:
/// it is in the total of its source (posted and not reversed).</summary>
public sealed record FamilyPaymentItem(
    Guid TransactionId, string Number, DateOnly Date, string Source, Guid FundId, string FundNameAr, decimal? Amount, string Status,
    bool IsReversed, bool Counted);

/// <summary>What named the family on the document.</summary>
public static class FamilyPaymentSources
{
    /// <summary>An expense entered by hand with the family as payee.</summary>
    public const string Direct = "Direct";

    /// <summary>An expense made from the family's needs.</summary>
    public const string Need = "Need";

    /// <summary>A sponsorship disbursement order.</summary>
    public const string Sponsorship = "Sponsorship";

    /// <summary>A loan paid out to a borrower linked to the family.</summary>
    public const string Loan = "Loan";
}
