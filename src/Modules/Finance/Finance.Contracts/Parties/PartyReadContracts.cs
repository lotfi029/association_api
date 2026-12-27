using BuildingBlocks.Messaging;

namespace Finance.Contracts.Parties;

// PTY phase 5: the party accounts reads, statement and reports. Readable with Finance.Transactions.View OR
// Beneficiaries.Sponsorships.View. Money is decided on the server: without Finance.Transactions.View every amount is null
// (never zero) and no fund scope applies (the redacted reader holds no money permission); with it, amounts are summed over
// the funds in the caller's scope. Enum-like fields carry the enum names (PartyType Sponsor / Family / Association, status
// Active / Closed, kind Payment … Reversal, direction In / Out); the Arabic words are FinanceEnumLabels / web enum-labels.ts.

/// <summary><c>GET /api/finance/party-accounts</c>. <see cref="Type"/> Sponsor / Family / Association (null = all; the
/// association row is in the set only then or with Association). <see cref="Search"/> matches the name or the account
/// number. <see cref="HasWaiting"/> keeps parties with (true) or without (false) planned lines on Draft documents.</summary>
public sealed record GetPartyAccountsQuery(string? Type, string? Search, bool? HasWaiting, int? Page, int? PageSize)
    : IQuery<IReadOnlyList<PartyAccountRow>>;

/// <summary><c>GET /api/finance/party-accounts/facets</c> - the same filters as the list.</summary>
public sealed record GetPartyAccountFacetsQuery(string? Type, string? Search, bool? HasWaiting) : IQuery<PartyAccountFacets>;

/// <summary>One party. <see cref="Id"/> / <see cref="Number"/> are null while the party has no account yet (it shows at zero).
/// <see cref="Balance"/> = Σ posted In − Out; <see cref="Waiting"/> = Σ signed planned lines of Draft / pending documents.
/// Both null without Finance.Transactions.View. <see cref="PartyActive"/> is the sponsor's or family's own active flag.</summary>
public sealed record PartyAccountRow(
    Guid? Id, string? Number, string PartyType, Guid? PartyId, string NameAr, string Status, bool PartyActive,
    decimal? Balance, decimal? Waiting, bool HasWaiting, DateOnly? LastMovementOn);

/// <summary>The facet counts: <see cref="Type"/> per party type, <see cref="HasWaiting"/> keyed "true" / "false". PTY close-out C:
/// <c>Totals</c> - the KPI figures of the list with the same filters (null without Finance.Transactions.View).</summary>
public sealed record PartyAccountFacets(int Total, PartyAccountFacetGroups Facets, PartyAccountTotals? Totals = null);

/// <summary>PTY close-out C: the sponsors' total, the association's money and what waits for posting (Σ the waiting of the
/// sponsors and the association), over exactly the parties the list returns for the same type / search / hasWaiting and
/// the caller's fund scope.</summary>
public sealed record PartyAccountTotals(decimal Sponsors, decimal Association, decimal Waiting);

public sealed record PartyAccountFacetGroups(IReadOnlyDictionary<string, int> Type, IReadOnlyDictionary<string, int> HasWaiting);

/// <summary><c>GET /api/finance/party-accounts/{id}</c>.</summary>
public sealed record GetPartyAccountQuery(Guid Id) : IQuery<PartyAccountDetail>;

/// <summary><c>GET /api/finance/party-accounts/by-party?type&amp;partyId</c> - a sponsor or family, opened or not.</summary>
public sealed record GetPartyAccountByPartyQuery(string? Type, Guid? PartyId) : IQuery<PartyAccountDetail>;

/// <summary>A party account's header. Amounts null without Finance.Transactions.View.</summary>
public sealed record PartyAccountDetail(
    Guid? Id, string? Number, string PartyType, Guid? PartyId, string NameAr, string Status, bool PartyActive,
    Guid? FreeFundId, string? FreeFundNameAr,
    decimal? Balance, decimal? Waiting, decimal? TotalIn, decimal? TotalOut, DateOnly? LastMovementOn);

/// <summary><c>GET /api/finance/party-accounts/{id}/pockets</c>.</summary>
public sealed record GetPartyPocketsQuery(Guid Id) : IQuery<IReadOnlyList<PartyPocketRow>>;

/// <summary>One pocket: <see cref="SponsorshipId"/> null = «رصيد حر». <see cref="SpendLimit"/> null = no limit (or no money
/// permission - amounts are null then).</summary>
public sealed record PartyPocketRow(
    Guid FundId, string FundNameAr, Guid? SponsorshipId, string? SponsorshipNumber, string? SponsorshipNameAr,
    decimal? Balance, decimal? Waiting, decimal? SpendLimit);

/// <summary><c>GET /api/finance/party-accounts/{id}/statement</c>. Default period: this month to today.</summary>
public sealed record GetPartyStatementQuery(Guid Id, DateOnly? From, DateOnly? To, Guid? FundId, Guid? SponsorshipId)
    : IQuery<PartyStatement>;

/// <summary>Opening (Σ before <see cref="From"/>) + the rows' In − Out = <see cref="Closing"/>. <see cref="Waiting"/> lists
/// the planned lines of documents not posted yet («بانتظار الترحيل»); they are not in the balance.</summary>
public sealed record PartyStatement(
    Guid AccountId, string Number, string PartyType, string NameAr, DateOnly From, DateOnly To, Guid? FundId, Guid? SponsorshipId,
    decimal? Opening, IReadOnlyList<PartyStatementRow> Rows, IReadOnlyList<PartyStatementWaiting> Waiting, decimal? Closing);

/// <summary>One movement. <see cref="CounterpartNameAr"/>: on a payer's row the family helped, on a family's row who paid.</summary>
public sealed record PartyStatementRow(
    DateOnly Date, Guid? TransactionId, string? DocumentNumber, Guid FundId, string FundNameAr, Guid? SponsorshipId,
    string? SponsorshipNumber, string Kind, string Direction, string? CounterpartNameAr, decimal? In, decimal? Out, decimal? Running);

public sealed record PartyStatementWaiting(
    Guid TransactionId, string DocumentNumber, DateOnly Date, Guid FundId, string FundNameAr, Guid? SponsorshipId, string? SponsorshipNumber,
    string Kind, string Direction, decimal? Amount);

// ---------------- reports (/api/finance/reports, Finance.Reports.View; CSV needs Finance.Reports.Export) ----------------

/// <summary>«أرصدة الكفلاء»: every non-zero pocket on <see cref="AsOf"/> (default today), per party; <see cref="Type"/>
/// Sponsor (default) / Family / Association; one fund or all in scope.</summary>
public sealed record GetPartyBalancesReportQuery(DateOnly? AsOf, string? Type, Guid? FundId) : IQuery<PartyBalancesReport>;

public sealed record PartyBalancesReport(DateOnly AsOf, string Type, Guid? FundId, IReadOnlyList<PartyBalanceLine> Lines, decimal Total);

public sealed record PartyBalanceLine(
    Guid AccountId, string Number, Guid? PartyId, string NameAr, Guid FundId, string FundNameAr, Guid? SponsorshipId, string? SponsorshipNumber,
    decimal Balance);

/// <summary>«ما صُرف للأسر»: what each family received (posted documents, not reversed, without loans) in the period, by
/// sponsorship and payer. <see cref="FamilyId"/> narrows to one family. The total of a family = <c>FamilyPayments.Received</c>
/// of its page for the same period and caller.</summary>
public sealed record GetFamilyReceivedReportQuery(DateOnly? From, DateOnly? To, Guid? FamilyId) : IQuery<FamilyReceivedReport>;

public sealed record FamilyReceivedReport(DateOnly From, DateOnly To, Guid? FamilyId, IReadOnlyList<FamilyReceivedLine> Lines, decimal Total);

/// <summary>One family × sponsorship × payer. <see cref="PayerType"/> Program / Sponsor / Association / Mixed. The money of a program is all its
/// sponsors', so a program pays, never one of them; <see cref="SponsorshipNumber"/> is then its pocket's code.</summary>
public sealed record FamilyReceivedLine(
    Guid FamilyId, string FamilyNumber, string FamilyNameAr, Guid? SponsorshipId, string? SponsorshipNumber, string PayerType,
    string PayerNameAr, decimal Amount);

/// <summary>«أموال الجمعية»: the association's pocket per fund on <see cref="AsOf"/> (default today), funds in scope.</summary>
public sealed record GetAssociationMoneyReportQuery(DateOnly? AsOf) : IQuery<AssociationMoneyReport>;

public sealed record AssociationMoneyReport(DateOnly AsOf, IReadOnlyList<AssociationMoneyLine> Lines, decimal Total);

public sealed record AssociationMoneyLine(Guid FundId, string FundNameAr, string FundKind, decimal Balance);

// ---------------- the party on a transaction (the register filter and its rows) ----------------

/// <summary>The party a document is about: the sponsor or family its party rows (posted) or planned lines name, else its
/// family payee. Null when the document is the association's only.</summary>
public sealed record TransactionParty(string Type, Guid? Id, string NameAr);

/// <summary>One party line of a document - posted (<see cref="Posted"/>) or planned on a Draft.</summary>
public sealed record TransactionPartyLineItem(
    bool Posted, string PartyType, Guid? PartyId, string NameAr, Guid FundId, Guid? SponsorshipId, string Kind, string Direction,
    decimal Amount, string? ForNameAr);
