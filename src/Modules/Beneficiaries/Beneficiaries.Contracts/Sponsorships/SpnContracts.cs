using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

// SPN (the sponsorship engine, schema spn). Enum values cross this boundary as their English names:
// Unit Day|Week|Month|Year; Kind OneTime|Repeating; Nature Cash|Goods; PriceSource Manual|Inventory;
// need Status Draft|PendingApproval|Approved|Sponsored|Ended|Cancelled; cost Kind Cost|CashAlternative,
// cost Status Proposed|Approved|Rejected; sponsorship Type Direct|Batch, Status Draft|Active|Suspended|Closed;
// member Share Full|Fixed|Responsible, PaysIn Cash|Goods, Status Active|Ended; assignment Source File|Engine,
// Status Active|Ended.

// ---------- masters and settings ----------

public sealed record SpnDurationTypeItem(Guid Id, string NameAr, string Unit, int Every, int SortOrder, bool IsActive);

public sealed record GetSpnDurationTypesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<SpnDurationTypeItem>>;

public sealed record CreateSpnDurationTypeCommand(string NameAr, string Unit, int Every, int SortOrder) : ICommand<Guid>;

public sealed record SpnDurationTypeRequest(string NameAr, string Unit, int Every, int SortOrder, bool IsActive);

public sealed record UpdateSpnDurationTypeCommand(Guid Id, string NameAr, string Unit, int Every, int SortOrder, bool IsActive) : ICommand;

/// <summary>Grace days decide «متأخر»; a need whose cost is at most <see cref="ApprovalLimit"/> is approved on submit (0 = off).</summary>
public sealed record SpnSettings(int MonthSwitchDay, int GraceDays, decimal ApprovalLimit, DateTime? UpdatedAtUtc);

public sealed record GetSpnSettingsQuery : IQuery<SpnSettings>;

public sealed record UpdateSpnSettingsCommand(int MonthSwitchDay, int GraceDays, decimal ApprovalLimit) : ICommand;

public sealed record SpnFundItem(Guid Id, string Code, string NameAr, bool IsActive);

public sealed record GetSpnFundsQuery(bool ActiveOnly) : IQuery<IReadOnlyList<SpnFundItem>>;

/// <summary>A sponsor = a supplier that is not a vendor.</summary>
public sealed record SpnSponsorItem(Guid Id, string NameAr, string SupplierType, string? Phone, bool IsActive);

public sealed record GetSpnSponsorsQuery(string? Search, IReadOnlyList<Guid>? Ids, bool ActiveOnly) : IQuery<IReadOnlyList<SpnSponsorItem>>;

public sealed record SpnItemRef(Guid Id, string Sku, string NameAr, string UnitNameAr, bool AllowsFractions, bool IsActive);

public sealed record GetSpnItemsQuery(string? Search, IReadOnlyList<Guid>? Ids) : IQuery<IReadOnlyList<SpnItemRef>>;

public sealed record SpnWarehouseItem(Guid Id, string Code, string NameAr, bool IsActive);

public sealed record GetSpnWarehousesQuery : IQuery<IReadOnlyList<SpnWarehouseItem>>;

/// <summary>The item's moving-average rate in a warehouse and what is free there (actual − draft issues).</summary>
public sealed record SpnInventoryRate(Guid ItemId, Guid WarehouseId, decimal Rate, decimal Available);

public sealed record GetSpnInventoryRateQuery(Guid ItemId, Guid WarehouseId) : IQuery<SpnInventoryRate>;

// ---------- needs and their costs ----------

/// <summary>NWF (Q2): a sponsorship need no longer names a case-study line - sponsorship is not a need type (D3).</summary>
public sealed record SpnNeedInput(
    Guid? BeneficiaryId, string TitleAr, string Kind, string Nature, Guid? DurationTypeId, DateOnly DueDate,
    DateOnly? EndDate, Guid? ItemId, Guid? WarehouseId, string PriceSource, string? Notes);

/// <summary>Either a quantity × a unit price (goods; with an Inventory price the unit price is read, never sent) or an amount.</summary>
public sealed record SpnCostInput(decimal? Quantity, decimal? UnitPrice, decimal? Amount);

/// <summary>A need for a family (<see cref="FamilyId"/>) or for a sponsor (<see cref="RecipientSupplierId"/>, SPN-R) - exactly
/// one. A sponsor need names no person and no need line.</summary>
public sealed record CreateSpnNeedCommand(
    Guid? FamilyId, SpnNeedInput Need, SpnCostInput? Cost, SpnCostInput? CashAlternative, Guid? RecipientSupplierId = null) : ICommand<Guid>;

/// <summary>SPN-R: who a need is for. Kind <c>Family</c> («أسرة») or <c>Sponsor</c> («كفيل»); a sponsor has no number.</summary>
public sealed record SpnRecipient(string Kind, Guid Id, string? Number, string? NameAr);

public sealed record SpnNeedRequest(SpnNeedInput Need, SpnCostInput? Cost, SpnCostInput? CashAlternative);

/// <summary>Draft only. A cost given replaces the draft's proposed row of that kind.</summary>
public sealed record UpdateSpnNeedCommand(Guid Id, SpnNeedInput Need, SpnCostInput? Cost, SpnCostInput? CashAlternative) : ICommand;

/// <summary>Activates the need («تفعيل»): answers its new status, <c>Approved</c>.</summary>
public sealed record SubmitSpnNeedCommand(Guid Id) : ICommand<string>;

public sealed record ReturnSpnNeedCommand(Guid Id, string Reason) : ICommand;

public sealed record SpnReasonRequest(string Reason);

/// <summary>The optional body of «تنفيذ»: an account to post the expense at once, and the answer to a short pocket.</summary>
public sealed record SpnExecuteRequest(Guid? AccountId, ShortFundAnswer? Consent = null);

/// <summary>PTY decision 14: the optional body of «تأكيد» a payment - an account to post the income at once.</summary>
public sealed record SpnPostRequest(Guid? AccountId);

public sealed record SpnEndRequest(DateOnly On, string Reason);

/// <summary>The body of «إغلاق البرنامج». <see cref="ToFundId"/> and <see cref="Reason"/> are asked only when the pocket holds money.</summary>
public sealed record SpnCloseRequest(DateOnly On, string? Reason = null, Guid? ToFundId = null);

public sealed record EndSpnNeedCommand(Guid Id, DateOnly On, string Reason) : ICommand;

/// <summary>A price change of an approved need, from <see cref="EffectiveFrom"/> (after its last approved change).</summary>
public sealed record ProposeSpnCostCommand(Guid NeedId, string Kind, SpnCostInput Cost, DateOnly EffectiveFrom, string Reason) : ICommand<Guid>;

public sealed record SpnProposeCostRequest(string Kind, SpnCostInput Cost, DateOnly EffectiveFrom, string Reason);

public sealed record DecideSpnCostCommand(Guid CostId, bool Approve, string? Note) : ICommand;

public sealed record SpnDecisionRequest(bool Approve, string? Note);

public sealed record SpnNeedSummary(
    Guid Id, string Number, Guid? FamilyId, string? FamilyNumber, string? FamilyNameAr, Guid? BeneficiaryId, string? BeneficiaryNameAr,
    string TitleAr, string Kind, string Nature, Guid? DurationTypeId, string? DurationNameAr, DateOnly DueDate, DateOnly? EndDate,
    Guid? ItemId, Guid? WarehouseId, decimal? Quantity, string Status, decimal? CurrentAmount, decimal? CashAlternativeAmount,
    bool HasPendingCost, Guid? SponsorshipId, string? SponsorshipNumber, string? SponsorshipNameAr, SpnRecipient Recipient);

public sealed record GetSpnNeedsQuery(
    Guid? FamilyId, string? Status, Guid? SponsorshipId, bool? Unassigned, string? Nature, string? Search, int? Page, int? PageSize,
    Guid? SupplierId = null) : IQuery<IReadOnlyList<SpnNeedSummary>>;

public sealed record SpnCostItem(
    Guid Id, string Kind, decimal? Quantity, decimal? UnitPrice, decimal Amount, string PriceSource, DateOnly EffectiveFrom, string Status,
    string? Reason, Guid ProposedBy, DateTime ProposedAtUtc, Guid? DecidedBy, DateTime? DecidedAtUtc, string? DecisionNote);

public sealed record SpnEventItem(Guid Id, string Subject, Guid SubjectId, string Kind, string? NoteAr, Guid? EmployeeId, DateTime AtUtc);

public sealed record SpnNeedDetail(
    SpnNeedSummary Need, string PriceSource, string? Notes, Guid CreatedBy, Guid? SubmittedBy, Guid? ApprovedBy,
    DateTime? ApprovedAtUtc, string? EndReason, DateOnly? EndedOn, IReadOnlyList<SpnCostItem> Costs,
    IReadOnlyList<SpnAssignmentItem> Assignments, IReadOnlyList<SpnEventItem> Events, bool CanActivate);

public sealed record GetSpnNeedQuery(Guid Id) : IQuery<SpnNeedDetail>;

/// <summary>«بانتظار الاعتماد»: a submitted need (<see cref="CostId"/> null) or a proposed price change.</summary>
public sealed record SpnPendingItem(
    Guid NeedId, string NeedNumber, string? FamilyNameAr, string TitleAr, Guid? CostId, string? CostKind, decimal? Amount,
    DateOnly? EffectiveFrom, string? Reason, Guid ProposedBy, DateTime ProposedAtUtc, bool CanDecide, SpnRecipient Recipient);

public sealed record GetSpnPendingQuery : IQuery<IReadOnlyList<SpnPendingItem>>;

// ---------- sponsorships, sponsors and assignments ----------

/// <summary>No fund: every program gets a pocket of its own (association_docs#221).</summary>
public sealed record SpnSponsorshipInput(
    string NameAr, int? TargetFamilies, DateOnly StartDate, DateOnly? EndDate, string? Notes);

public sealed record SpnMemberInput(
    Guid SupplierId, string Share, string PaysIn, Guid? DurationTypeId, decimal? Amount, DateOnly StartDate, DateOnly? EndDate, string? Notes);

/// <summary>A direct sponsorship may name its sponsor in the same request (<see cref="Sponsor"/>, share Full).</summary>
public sealed record CreateSpnSponsorshipCommand(string Type, SpnSponsorshipInput Sponsorship, SpnMemberInput? Sponsor) : ICommand<Guid>;

public sealed record SpnSponsorshipRequest(string Type, SpnSponsorshipInput Sponsorship, SpnMemberInput? Sponsor);

public sealed record SpnSponsorshipUpdateRequest(string NameAr, int? TargetFamilies, DateOnly StartDate, DateOnly? EndDate, string? Notes);

public sealed record UpdateSpnSponsorshipCommand(
    Guid Id, string NameAr, int? TargetFamilies, DateOnly StartDate, DateOnly? EndDate, string? Notes) : ICommand;

/// <summary>Action = activate | suspend | resume.</summary>
public sealed record ChangeSpnSponsorshipCommand(Guid Id, string Action) : ICommand;

public sealed record CloseSpnSponsorshipCommand(Guid Id, DateOnly On, string? Reason, Guid? ToFundId) : ICommand;

public sealed record GetSpnCloseCheckQuery(Guid Id) : IQuery<SpnCloseCheck>;

/// <summary>What closing the program would meet. <see cref="Waiting"/>: documents that wait to be posted on its pocket (it can't close).
/// <see cref="CanMove"/>: the caller may move the money left. The figures are null, and the parts empty, for a caller who may not see
/// them.</summary>
public sealed record SpnCloseCheck(bool HasMoney, int Waiting, bool CanMove, decimal? Balance, IReadOnlyList<SpnCloseCheckPart> Parts);

public sealed record SpnCloseCheckPart(string AccountNameAr, decimal Amount);

public sealed record AddSpnMemberCommand(Guid SponsorshipId, SpnMemberInput Member) : ICommand<Guid>;

public sealed record SpnMemberUpdateRequest(string PaysIn, DateOnly? EndDate, string? Notes);

public sealed record UpdateSpnMemberCommand(Guid MemberId, string PaysIn, DateOnly? EndDate, string? Notes) : ICommand;

/// <summary>Ends a sponsor's part; the needs assigned to him go to the pool.</summary>
public sealed record EndSpnMemberCommand(Guid MemberId, DateOnly On, string Reason) : ICommand;

public sealed record SpnMemberAmountRequest(decimal Amount, DateOnly EffectiveFrom, string? Reason);

public sealed record SetSpnMemberAmountCommand(Guid MemberId, decimal Amount, DateOnly EffectiveFrom, string? Reason) : ICommand;

public sealed record SpnAssignRequest(Guid NeedId, Guid? MemberId, DateOnly FromDate);

public sealed record AssignSpnNeedCommand(Guid SponsorshipId, Guid NeedId, Guid? MemberId, DateOnly FromDate) : ICommand<Guid>;

public sealed record SpnReassignRequest(Guid? MemberId);

/// <summary>A batch only: move the need to another responsible sponsor, or to the pool (null).</summary>
public sealed record ReassignSpnNeedCommand(Guid AssignmentId, Guid? MemberId) : ICommand;

public sealed record EndSpnAssignmentCommand(Guid AssignmentId, DateOnly On, string Reason) : ICommand;

public sealed record SpnSponsorshipSummary(
    Guid Id, string Number, string Type, string NameAr, Guid FundId, string? FundNameAr, string Status, DateOnly StartDate,
    DateOnly? EndDate, int? TargetFamilies, int ActiveFamilies, int ActiveNeeds, int ActiveMembers, string? SponsorsAr);

public sealed record GetSpnSponsorshipsQuery(
    string? Type, string? Status, Guid? FundId, Guid? SupplierId, Guid? FamilyId, string? Search, int? Page, int? PageSize,
    Guid? RecipientSupplierId = null) : IQuery<IReadOnlyList<SpnSponsorshipSummary>>;

public sealed record SpnMemberAmountItem(Guid Id, decimal Amount, DateOnly EffectiveFrom, string? Reason, DateTime CreatedAtUtc);

public sealed record SpnMemberItem(
    Guid Id, Guid SupplierId, string? SupplierNameAr, string? Phone, string Share, string PaysIn, Guid? DurationTypeId, string? DurationNameAr,
    decimal? CurrentAmount, DateOnly StartDate, DateOnly? EndDate, string Status, string? EndReason, string? Notes, int ActiveNeeds,
    IReadOnlyList<SpnMemberAmountItem> Amounts);

public sealed record SpnAssignmentItem(
    Guid Id, Guid NeedId, string NeedNumber, string TitleAr, string Nature, Guid SponsorshipId, string SponsorshipNumber,
    Guid? FamilyId, string? FamilyNumber, string? FamilyNameAr, string? BeneficiaryNameAr, Guid? MemberId, string? MemberNameAr,
    DateOnly FromDate, DateOnly? ToDate, string Source, string Status, string? EndReason, decimal? CurrentAmount, SpnRecipient Recipient);

public sealed record SpnSponsorshipDetail(
    SpnSponsorshipSummary Sponsorship, string? Notes, string? CloseReason, DateOnly? ClosedOn, IReadOnlyList<SpnMemberItem> Members,
    IReadOnlyList<SpnAssignmentItem> Assignments, IReadOnlyList<SpnEventItem> Events);

public sealed record GetSpnSponsorshipQuery(Guid Id) : IQuery<SpnSponsorshipDetail>;

// ---------- payments and money (payment Status Pending|Approved|Rejected|Cancelled) ----------

/// <summary>A sponsor's payment into a sponsorship (and so its fund). It counts once another person approves it.</summary>
public sealed record SpnPaymentRequest(Guid MemberId, decimal Amount, DateOnly PaidOn, string? Reference, string? Notes);

public sealed record RecordSpnPaymentCommand(Guid SponsorshipId, Guid MemberId, decimal Amount, DateOnly PaidOn, string? Reference, string? Notes)
    : ICommand<Guid>;

/// <summary>PTY decision 14: <see cref="AccountId"/> posts the income at once from that account (Finance.Transactions.Submit).</summary>
public sealed record DecideSpnPaymentCommand(Guid Id, bool Approve, string? Note) : ICommand
{
    public Guid? AccountId { get; init; }
}

public sealed record CancelSpnPaymentCommand(Guid Id, string Reason) : ICommand;

public sealed record SpnPaymentItem(
    Guid Id, string Number, Guid SponsorshipId, string SponsorshipNumber, string SponsorshipNameAr, Guid MemberId, Guid SupplierId,
    string? SupplierNameAr, Guid FundId, string? FundNameAr, decimal Amount, DateOnly PaidOn, string Status, string? Reference, string? Notes,
    Guid RecordedBy, DateTime RecordedAtUtc, Guid? DecidedBy, DateTime? DecidedAtUtc, string? DecisionNote, bool CanDecide,
    string? FinanceState = null);

public sealed record GetSpnPaymentsQuery(
    Guid? SponsorshipId, Guid? MemberId, Guid? SupplierId, Guid? FundId, string? Status, DateOnly? From, DateOnly? To, int? Page, int? PageSize)
    : IQuery<IReadOnlyList<SpnPaymentItem>>;

/// <summary>A fund's money across every sponsorship linked to it: approved payments in, executed orders out.
/// Balance = Received − Spent, «المتبقي من المحصّل»; Pending payments don't count yet, nor do the orders in <see cref="Waiting"/>
/// («بانتظار الترحيل»: executed, their money not posted). <see cref="RealBalance"/> is what the fund
/// itself holds in Finance: null for a caller who may not see it (<c>IFundCheckReader</c> decides), never 0.</summary>
public sealed record SpnFundMoney(
    Guid FundId, string? FundNameAr, decimal Received, decimal Spent, decimal Pending, decimal Balance, decimal? RealBalance = null,
    decimal Waiting = 0);

/// <summary>One sponsor's figures as of today. Required = his dues up to today; Late = the uncovered dues past their date plus
/// grace (his payments cover the oldest dues first); Advance = what he paid beyond today's dues.</summary>
public sealed record SpnMemberMoney(
    Guid MemberId, Guid SupplierId, string? SupplierNameAr, string Share, string Status, decimal Required, decimal Paid, decimal Pending,
    decimal Late, int LateCount, decimal Advance, DateOnly? NextDue, decimal? NextAmount);

/// <summary>A sponsorship's money: its own payments and spending, its fund, and each sponsor. <see cref="PoolDue"/> = the dues no
/// sponsor is responsible for (a batch's pool) up to today. <see cref="Waiting"/>: its orders whose money isn't posted.</summary>
public sealed record SpnSponsorshipMoney(
    Guid SponsorshipId, DateOnly AsOf, decimal Received, decimal Spent, decimal Pending, decimal PoolDue, SpnFundMoney Fund,
    IReadOnlyList<SpnMemberMoney> Members, decimal Waiting = 0);

public sealed record GetSpnSponsorshipMoneyQuery(Guid SponsorshipId) : IQuery<SpnSponsorshipMoney>;

public sealed record GetSpnFundMoneyQuery(Guid FundId) : IQuery<SpnFundMoney>;

/// <summary>One due of a sponsor: Covered = his payments cover it (oldest first); Late = not covered and past its date plus grace.</summary>
public sealed record SpnStatementDue(DateOnly Day, Guid? NeedId, string? NeedNumber, string TitleAr, decimal Amount, decimal Covered, bool IsLate);

public sealed record SpnStatementPayment(Guid Id, string Number, DateOnly PaidOn, decimal Amount, string Status, string? Reference);

public sealed record SpnMemberStatement(
    SpnMemberMoney Member, Guid SponsorshipId, string SponsorshipNumber, string SponsorshipNameAr, DateOnly From, DateOnly To,
    IReadOnlyList<SpnStatementDue> Dues, IReadOnlyList<SpnStatementPayment> Payments);

/// <summary>Default range: the sponsor's start → today + 3 months; at most 2 years.</summary>
public sealed record GetSpnMemberStatementQuery(Guid MemberId, DateOnly? From, DateOnly? To) : IQuery<SpnMemberStatement>;

// ---------- disbursement (phase 5) ----------

/// <summary>One due row ready to disburse. <see cref="Funding"/>: Member (the sponsor's payments cover it), Pool (no
/// responsible sponsor, the fund covers it), Advance (a late sponsor - the fund advances it), Held (the pocket can't cover it: it may still be ordered, and
/// the rest is asked for when the order is paid).
/// <see cref="Kind"/> Cash / Goods (a goods need paid in cash by its sponsor is Cash - the cash alternative).</summary>
public sealed record SpnDueRow(
    Guid SponsorshipId, string SponsorshipNumber, string SponsorshipNameAr, Guid FundId, Guid AssignmentId, Guid NeedId, string? NeedNumber,
    string TitleAr, Guid? FamilyId, string? FamilyNumber, string? FamilyNameAr, Guid? BeneficiaryId, string? BeneficiaryNameAr, DateOnly Day,
    string Kind, decimal Amount, decimal? Quantity, Guid? ItemId, Guid? WarehouseId, Guid? MemberId, string? MemberNameAr, string Funding,
    bool IsCashAlternative, SpnRecipient Recipient);

/// <summary><see cref="Total"/> counts the rows; <see cref="DueTotal"/> is their money, cash and goods, held or not.</summary>
public sealed record SpnDueList(
    DateOnly To, int Total, decimal CashTotal, decimal HeldTotal, IReadOnlyList<SpnDueRow> Rows, decimal DueTotal = 0);

public sealed record GetSpnDueQuery(Guid? SponsorshipId, Guid? FundId, DateOnly? From, DateOnly? To, string? Kind) : IQuery<SpnDueList>;

public sealed record SpnDuePick(Guid AssignmentId, DateOnly Day);

public sealed record CreateSpnOrderCommand(Guid SponsorshipId, string Kind, IReadOnlyList<SpnDuePick> Rows, string? Notes) : ICommand<Guid>;

/// <summary>«تنفيذ». <paramref name="AccountId"/> posts the cash at once from that account, for a caller who holds
/// Finance.Transactions.Submit; without it the money waits as a Draft for someone who does (association_docs#222).
/// <paramref name="Consent"/> answers a pocket that doesn't cover the order.</summary>
public sealed record ExecuteSpnOrderCommand(Guid Id, Guid? AccountId = null, ShortFundAnswer? Consent = null) : ICommand;

public sealed record CancelSpnOrderCommand(Guid Id, string Reason) : ICommand;

/// <summary>Delivery of one line: <see cref="Delivered"/> needs a proof file (.jpg/.jpeg/.png/.pdf, ≤ 10 MB); not delivered
/// needs a note. <see cref="Content"/> null with a file = over 10 MB.</summary>
public sealed record ConfirmSpnOrderLineCommand(Guid OrderId, Guid LineId, bool Delivered, string? Note, byte[]? Content, string? FileName)
    : ICommand;

public sealed record SpnOrderSummary(
    Guid Id, string Number, Guid SponsorshipId, string SponsorshipNumber, string SponsorshipNameAr, Guid FundId, string? FundNameAr, string Kind,
    string Status, decimal Total, int LineCount, int ConfirmedCount, Guid PreparedBy, DateTime CreatedAtUtc, Guid? ApprovedBy,
    DateTime? ApprovedAtUtc, Guid? ExecutedBy, DateTime? ExecutedAtUtc, string? CancelReason, bool CanExecute,
    string? FinanceState = null);

public sealed record GetSpnOrdersQuery(
    Guid? SponsorshipId, Guid? FundId, string? Status, string? Kind, int? Page, int? PageSize) : IQuery<IReadOnlyList<SpnOrderSummary>>;

public sealed record SpnOrderLineItem(
    Guid Id, Guid AssignmentId, Guid NeedId, string? NeedNumber, string? NeedTitleAr, Guid? FamilyId, string? FamilyNumber, string? FamilyNameAr,
    Guid? BeneficiaryId, string? BeneficiaryNameAr, DateOnly DueDate, decimal Amount, decimal? Quantity, Guid? ItemId, string? ItemNameAr,
    Guid? WarehouseId, string? WarehouseNameAr, string FundedBy, Guid? MemberId, string? MemberNameAr, string Delivery, string? ProofFileName,
    string? DeliveryNote, Guid? ConfirmedBy, DateTime? ConfirmedAtUtc, string? IssueNumber, string? IssueStatus, SpnRecipient Recipient);

public sealed record SpnOrderDetail(SpnOrderSummary Order, string? Notes, decimal? FundBalanceAtExecution, IReadOnlyList<SpnOrderLineItem> Lines);

public sealed record GetSpnOrderQuery(Guid Id) : IQuery<SpnOrderDetail>;

public sealed record SpnProofFile(string FileName, string ContentType, string FullPath);

public sealed record GetSpnOrderLineProofQuery(Guid OrderId, Guid LineId) : IQuery<SpnProofFile>;

// ---------- dashboard and reports (phase 6) ----------

/// <summary>One sponsorship on the dashboard, as of today: Required / Collected / Late come from its sponsors' dues and
/// approved payments (oldest due first); the next due is the earliest due after today.</summary>
public sealed record SpnDashboardRow(
    Guid SponsorshipId, string Number, string NameAr, string Type, string Status, Guid FundId, string? FundNameAr, int Families, int ActiveNeeds,
    decimal Required, decimal Collected, decimal Late, int LateCount, DateOnly? NextDueOn, decimal? NextDueAmount);

/// <summary>The sponsorships dashboard. <see cref="Filter"/>: current (every live sponsorship), upcoming (a due in the next
/// <see cref="Days"/> days), late (a late sponsor).</summary>
public sealed record SpnDashboard(
    DateOnly Today, string Filter, int Days, int Sponsorships, decimal Required, decimal Collected, decimal Late, decimal Upcoming,
    int PendingApprovals, int UnassignedNeeds, int PendingPayments, int OpenOrders, IReadOnlyList<SpnDashboardRow> Rows);

public sealed record GetSpnDashboardQuery(string? Filter, int? Days, Guid? FundId) : IQuery<SpnDashboard>;

public sealed record SpnReportMember(
    Guid MemberId, string? SponsorNameAr, string Share, string Status, decimal Required, decimal Paid, decimal Late, decimal Advance, decimal Balance);

/// <summary>One need of a sponsorship in the range: its dues, and what was spent on it (executed orders in the range).</summary>
public sealed record SpnReportNeedRow(
    Guid? FamilyId, string? FamilyNumber, string? FamilyNameAr, Guid NeedId, string NeedNumber, string TitleAr, string Nature, decimal Due,
    decimal SpentCash, decimal GoodsQuantity, decimal GoodsValue, SpnRecipient Recipient);

/// <summary>A sponsorship over a range. Required = the dues in the range; Collected = approved payments dated in the range;
/// Spent = executed orders in the range; Deficit = max(0, Required − Collected). FundBalance = «المتبقي من المحصّل», as in
/// <see cref="SpnFundMoney"/>, and RealBalance the fund's own balance, null for whoever may not see it.</summary>
public sealed record SpnSponsorshipReport(
    DateOnly From, DateOnly To, Guid SponsorshipId, string Number, string NameAr, string Type, string Status, Guid FundId, string? FundNameAr,
    decimal Required, decimal Collected, decimal SpentCash, decimal SpentGoodsValue, decimal FundBalance, decimal Deficit,
    IReadOnlyList<SpnReportMember> Members, IReadOnlyList<SpnReportNeedRow> Needs, decimal? RealBalance = null);

public sealed record GetSpnSponsorshipReportQuery(Guid SponsorshipId, DateOnly? From, DateOnly? To) : IQuery<SpnSponsorshipReport>;

public sealed record SpnSponsorMonth(string Month, decimal Required, decimal Paid, decimal Late);

/// <summary>A family a sponsor pays for. With HideNames the label is «أسرة n» and no id is sent.</summary>
public sealed record SpnSponsorFamily(Guid? FamilyId, string Label, string? FamilyNumber, string SponsorshipNumber, int Needs, decimal Due);

/// <summary>Everything one sponsor (a supplier) owes and paid across his sponsorships, in a range.</summary>
public sealed record SpnSponsorReport(
    Guid SupplierId, string? SponsorNameAr, DateOnly From, DateOnly To, bool HideNames, decimal Required, decimal Paid, decimal Late,
    decimal Advance, IReadOnlyList<SpnSponsorMonth> Months, IReadOnlyList<SpnSponsorFamily> Families, IReadOnlyList<SpnStatementDue> Dues,
    IReadOnlyList<SpnStatementPayment> Payments);

public sealed record GetSpnSponsorReportQuery(Guid SupplierId, DateOnly? From, DateOnly? To, bool HideNames) : IQuery<SpnSponsorReport>;

/// <summary>One need of a family in a range: what was due, what reached the family (executed orders delivered or pending),
/// and what is not covered by any sponsorship.</summary>
public sealed record SpnFamilyNeedRow(
    Guid NeedId, string NeedNumber, string TitleAr, string Nature, string Status, string? BeneficiaryNameAr, string? SponsorshipNumber,
    string? SponsorNameAr, decimal Due, decimal ReceivedCash, decimal ReceivedGoodsQuantity, decimal ReceivedGoodsValue, decimal Uncovered);

public sealed record SpnFamilyReport(
    Guid FamilyId, string FamilyNumber, string FamilyNameAr, DateOnly From, DateOnly To, decimal Due, decimal Received, decimal Uncovered,
    IReadOnlyList<SpnFamilyNeedRow> Needs);

public sealed record GetSpnFamilyReportQuery(Guid FamilyId, DateOnly? From, DateOnly? To) : IQuery<SpnFamilyReport>;

public sealed record SpnOverallFund(
    Guid FundId, string? FundNameAr, int Sponsorships, decimal Required, decimal Collected, decimal Late, decimal SpentCash, decimal Balance);

public sealed record SpnTopSponsor(Guid SupplierId, string? NameAr, decimal Paid, decimal Late);

public sealed record SpnForecastMonth(string Month, decimal Due);

/// <summary>The whole engine in a range: money in and out, funds, the top 10 sponsors, the coming months' dues and the
/// approved needs no sponsorship covers (the first 50).</summary>
public sealed record SpnOverallReport(
    DateOnly From, DateOnly To, decimal Required, decimal Collected, decimal CollectionRate, decimal Late, decimal SpentCash,
    decimal SpentGoodsValue, int ActiveSponsorships, int SponsoredFamilies, int UnsponsoredNeeds, IReadOnlyList<SpnOverallFund> Funds,
    IReadOnlyList<SpnTopSponsor> TopSponsors, IReadOnlyList<SpnForecastMonth> Forecast, IReadOnlyList<SpnNeedSummary> Unsponsored);

public sealed record GetSpnOverallReportQuery(DateOnly? From, DateOnly? To, Guid? FundId, int? Months) : IQuery<SpnOverallReport>;

/// <summary>One line of a sponsor statement: a need (or a Fixed amount) and its price in the range, × occurrences.</summary>
public sealed record SpnStatementLine(
    Guid? FamilyId, string FamilyLabel, string? NeedNumber, string TitleAr, decimal? Quantity, decimal? UnitPrice, decimal Amount, int Occurrences);

public sealed record SpnStatementMember(
    Guid MemberId, string? SponsorNameAr, string Share, Guid SponsorshipId, string SponsorshipNumber, string SponsorshipNameAr,
    decimal? FixedAmount, decimal Total, IReadOnlyList<SpnStatementLine> Lines);

/// <summary>A change the sponsor is told about: Kind Added, Ended, CostChanged, AmountChanged.</summary>
public sealed record SpnStatementChange(string Kind, string TextAr, DateOnly On, decimal? Old, decimal? New, string? Reason);

public sealed record SpnSponsorStatement(
    DateOnly From, DateOnly To, DateOnly PreviousFrom, bool HideNames, decimal Total, IReadOnlyList<SpnStatementMember> Members,
    IReadOnlyList<SpnStatementChange> Changes);

/// <summary>The statement sent to a sponsor (<see cref="MemberId"/>) or to every sponsor of a sponsorship. Beneficiaries:
/// current (assignments live at the end of the range, default), selected (<see cref="FamilyIds"/>), all (every assignment in the
/// range). Default range: the coming month.</summary>
public sealed record GetSpnSponsorStatementQuery(
    Guid? MemberId, Guid? SponsorshipId, string? Beneficiaries, IReadOnlyList<Guid>? FamilyIds, DateOnly? From, DateOnly? To, bool HideNames)
    : IQuery<SpnSponsorStatement>;

/// <summary>A report as a file: <see cref="Report"/> is one of the five report queries above; Format csv | pdf | docx (xlsx is
/// the csv turned into a sheet on the way out).</summary>
public sealed record ExportSpnReportQuery(object Report, string Format) : IQuery<SpnExportFile>;

public sealed record SpnExportFile(byte[] Content, string ContentType, string FileName);

// ---------- the sponsors list («الكفلاء والمتبرعون») ----------

/// <summary>A donor-type supplier with this engine's figures for the current month. The money fields are null without
/// Sponsorships.View; <c>SponsorsKitchen</c> is null without a Kitchen view.</summary>
public sealed record SpnSponsorListItem(
    Guid Id, string NameAr, string SupplierType, string? Phone, string? Email, string? ContactPerson, bool IsActive, DateTime CreatedAtUtc,
    int? ActiveSponsorships, decimal? MonthlyCommitment, decimal? RequiredThisMonth, decimal? PaidThisMonth, decimal? RemainingThisMonth,
    decimal? LateEarlierMonths, decimal? TotalDue, decimal? Advance, DateOnly? LastPaymentDate, bool? IsLate, bool? SponsorsKitchen,
    string? Address, string? TaxNumber, string? Notes, int LiveNeedsForSponsor = 0);

/// <summary>Group filters are comma lists: types (supplier types), active (active|inactive), money (late|dueThisMonth|advance),
/// kitchen (yes). <c>FundId</c> narrows the money to that fund's sponsorships.</summary>
public sealed record GetSpnSponsorListQuery(
    string? Search, IReadOnlyList<string>? Types, IReadOnlyList<string>? Active, IReadOnlyList<string>? Money, IReadOnlyList<string>? Kitchen,
    Guid? FundId, int? Page, int? PageSize) : IQuery<IReadOnlyList<SpnSponsorListItem>>;

public sealed record SpnSponsorFacets(int Total, IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Facets);

public sealed record GetSpnSponsorFacetsQuery(GetSpnSponsorListQuery Filter) : IQuery<SpnSponsorFacets>;

public sealed record GetSpnSponsorQuery(Guid SupplierId) : IQuery<SpnSponsorListItem>;

/// <summary>PTY decision 14: an account a sponsorship document can be posted to at once (Finance's own list, copied - no
/// Contracts project references another's). <see cref="Available"/> = balance − what waiting expenses already hold.</summary>
public sealed record SpnPostAccount(Guid Id, string Number, string NameAr, decimal Balance, decimal Available);

/// <summary>What «تنفيذ» needs. <see cref="Accounts"/> is empty unless <see cref="CanPost"/>; whether the pocket covers the order is
/// <c>fund-check</c>'s question.</summary>
public sealed record SpnExecuteCheck(decimal Total, bool CanPost, IReadOnlyList<SpnPostAccount> Accounts);

public sealed record GetSpnOrderExecuteCheckQuery(Guid Id) : IQuery<SpnExecuteCheck>;

/// <summary>PTY decision 14: whether the caller may post a payment's income at once, and to which accounts.</summary>
public sealed record SpnPostOptions(bool CanPost, IReadOnlyList<SpnPostAccount> Accounts);

public sealed record GetSpnPaymentPostOptionsQuery(Guid Id) : IQuery<SpnPostOptions>;
