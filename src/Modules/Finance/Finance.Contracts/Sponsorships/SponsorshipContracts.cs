using BuildingBlocks.Messaging;

namespace Finance.Contracts.Sponsorships;

/// <summary>FR-34, the same numbers everywhere (one calculator). <see cref="Credit"/> is «رصيد دائن» (O4/R7) - BS-A5: no credit
/// is written any more; it reports only rows from before (decision 6: history, not shown by the web);
/// <see cref="CollectionRate"/> is paid-on-due-rows ÷ DueToDate, a percentage (never above 100 %). BS-A5: for an open-ended
/// sponsorship only the periods already started are expected. BS-A9: <see cref="Received"/> includes money paid in advance;
/// <see cref="Advance"/> («مدفوع مقدمًا») is the part paid on THIS sponsorship's periods that have not started, whatever its
/// status - not the dashboard's sponsor <c>advance</c>, which counts Active sponsorships only. <see cref="PaidToDate"/> is
/// what was paid on the periods due so far (the rate's numerator).</summary>
public sealed record SponsorshipTotals(
    decimal Expected, decimal DueToDate, decimal Received, decimal Pending, decimal Remaining, decimal Overdue, int OverdueCount,
    decimal Credit, decimal CollectionRate, decimal Advance, decimal PaidToDate);

/// <summary><see cref="State"/> Open/Suspended/Cancelled/Waived (stored); <see cref="PaymentStatus"/> Paid/PartiallyPaid/Unpaid
/// or the stored state (derived).</summary>
public sealed record InstallmentItem(
    Guid Id, int SeqNo, DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly DueDate, decimal ExpectedAmount, decimal PaidAmount,
    string State, string PaymentStatus, bool IsOverdue);

/// <summary>A payment (an income with this sponsorship) and how its money was allocated. BS-A9: the part beyond the whole
/// generated schedule is plain income (Amount − AllocatedToInstallments); <see cref="Credit"/> is only pre-BS-A5 credit.</summary>
public sealed record SponsorshipPaymentItem(
    Guid TransactionId, string Number, DateOnly Date, decimal Amount, string Status, Guid? ReversedByTransactionId,
    decimal AllocatedToInstallments, decimal Credit);

/// <remarks>SPM (plan §4.3): <see cref="Model"/> 1 legacy / 2 monthly, and for a Monthly row its <see cref="MonthlyAmount"/>,
/// months, need line (+ category name) and <see cref="ThisMonthStatus"/> = the SPONSOR's status in his own shown month
/// (None/Paid/Partial/Late/Unpaid), with <see cref="ThisMonthAr"/> that month's name. Appended (additive).
/// RD2 (P6/M5): <see cref="ThisMonthStatus"/> is appended last - None/Due/Partial/Paid/Late for the current
/// calendar month (<c>SponsorshipTotalsCalculator.ThisMonthStatus</c>), computed from the installments the read already
/// loads in one query for the whole page.
/// FAM-A6 (A6-5): <see cref="FamilyNumber"/> - the family's <c>BEN_</c> number, from the same directory batch
/// as <see cref="FamilyNameAr"/> (empty when the family can't be read, like the name) - is appended after
/// <see cref="Member"/>.</remarks>
public sealed record SponsorshipSummary(
    Guid Id, string Number, Guid SponsorSupplierId, string SponsorNameAr, Guid FamilyId, string FamilyNameAr, Guid FundId,
    decimal Amount, string Preset, string IntervalUnit, int IntervalCount, DateOnly StartDate, DateOnly? EndDate, string Status,
    SponsorshipTotals Totals, bool IsOpenEnded, SponsorshipMemberRef? Member, string FamilyNumber,
    string? ThisMonthStatus = null, int Model = 1, decimal? MonthlyAmount = null, DateOnly? StartMonth = null, DateOnly? EndMonth = null,
    Guid? NeedLineId = null, string? NeedCategoryNameAr = null, string? ThisMonthAr = null);

/// <remarks>FAM-A6 (A6-5): <see cref="FamilyNumber"/> (the family's <c>BEN_</c> number) is appended after
/// <see cref="History"/>.</remarks>
public sealed record SponsorshipDetail(
    Guid Id, string Number, Guid SponsorSupplierId, string SponsorNameAr, Guid FamilyId, string FamilyNameAr,
    Guid FundId, string FundNameAr, Guid CategoryId, string CategoryNameAr, decimal Amount, string Preset, string IntervalUnit, int IntervalCount,
    DateOnly StartDate, DateOnly? EndDate, string Status, string? Purpose, string? Notes, DateOnly? SuspendedFrom, string? CancelReason,
    string? CompleteReason, int GraceDays, SponsorshipTotals Totals,
    IReadOnlyList<InstallmentItem> Installments, IReadOnlyList<SponsorshipPaymentItem> Payments, bool IsOpenEnded, SponsorshipMemberRef? Member,
    IReadOnlyList<SponsorshipHistoryItem>? History = null, string? FamilyNumber = null,
    int Model = 1, decimal? MonthlyAmount = null, DateOnly? StartMonth = null, DateOnly? EndMonth = null, Guid? NeedLineId = null,
    string? NeedCategoryNameAr = null, string? ThisMonthStatus = null, string? ThisMonthAr = null);

/// <summary>CSV-1 (A-2). The list's figures over the whole filter, not the page: <see cref="Count"/> sponsorships, the
/// <see cref="Active"/> ones, the sums of each row's <see cref="SponsorshipTotals"/> (one calculator,
/// <c>SponsorshipTotalsCalculator</c>), and <see cref="OverdueCount"/> - the sponsorships with at least one overdue
/// installment (the web tile «N كفالة متأخرة»), not the installments.</summary>
public sealed record SponsorshipListTotals(int Count, int Active, decimal Received, decimal Remaining, decimal Overdue, int OverdueCount);

/// <summary>CSV-1: <see cref="Totals"/> is appended last (additive).</summary>
public sealed record SponsorshipPage(IReadOnlyList<SponsorshipSummary> Items, int TotalCount, int Page, int PageSize, SponsorshipListTotals Totals);

public sealed record GetSponsorshipsQuery(
    string? Status, Guid? SponsorId, Guid? FamilyId, bool OverdueOnly, int Page, int PageSize, Guid? BeneficiaryId = null, int? Model = null,
    Guid? FundId = null)
    : IQuery<SponsorshipPage>;

public sealed record GetSponsorshipQuery(Guid Id) : IQuery<SponsorshipDetail>;

/// <summary><see cref="Preset"/> Weekly / Monthly / Quarterly / SemiAnnual / Yearly / Custom; <see cref="IntervalUnit"/>
/// (Day/Week/Month/Year) and <see cref="IntervalCount"/> (1-366) are read for Custom only. <see cref="FundId"/> defaults to the
/// General fund, <see cref="CategoryId"/> to «كفالات». BS-A5: <see cref="EndDate"/> is optional - none = open-ended.</summary>
public sealed record CreateSponsorshipCommand(
    Guid SponsorSupplierId, Guid FamilyId, Guid? FundId, Guid? CategoryId, decimal Amount, string Preset, string? IntervalUnit,
    int? IntervalCount, DateOnly StartDate, DateOnly? EndDate, string? Purpose, string? Notes, Guid? BeneficiaryId = null) : ICommand<Guid>;

public sealed record UpdateSponsorshipCommand(
    Guid Id, Guid SponsorSupplierId, Guid FamilyId, Guid? FundId, Guid? CategoryId, decimal Amount, string Preset, string? IntervalUnit,
    int? IntervalCount, DateOnly StartDate, DateOnly? EndDate, string? Purpose, string? Notes, Guid? BeneficiaryId = null) : ICommand;

public sealed record ActivateSponsorshipCommand(Guid Id) : ICommand;

/// <summary>A new amount from <see cref="EffectiveDate"/> (unpaid, unstarted installments only). BS-A5: the end date is no
/// longer amended; <see cref="MakeOpenEnded"/> (R4) removes a closed-ended sponsorship's end date - never the reverse.</summary>
public sealed record AmendSponsorshipCommand(Guid Id, decimal Amount, DateOnly EffectiveDate, bool? MakeOpenEnded) : ICommand;

public sealed record SuspendSponsorshipCommand(Guid Id, DateOnly FromDate) : ICommand;

/// <remarks>SPM: <see cref="Month"/> (Monthly sponsorships only) is the first month counted again; default this month.</remarks>
public sealed record ResumeSponsorshipCommand(Guid Id, DateOnly? Month = null) : ICommand;

/// <remarks>SPM: <see cref="LastMonth"/> (Monthly only) is the last month counted; default this month.</remarks>
public sealed record CancelSponsorshipCommand(Guid Id, string Reason, DateOnly? LastMonth = null) : ICommand;

/// <summary><see cref="WaiveRemaining"/> must be true when installments are unpaid.</summary>
/// <remarks>SPM: «إنهاء» of a Monthly sponsorship - <see cref="LastMonth"/> is the last month counted (default this month);
/// <see cref="WaiveRemaining"/> is ignored for it.</remarks>
public sealed record CompleteSponsorshipCommand(Guid Id, string Reason, bool WaiveRemaining, DateOnly? LastMonth = null) : ICommand;

/// <summary>Records a payment: an Income (PendingApproval) of the sponsorship's fund and category, allocated when approved.</summary>
public sealed record RecordSponsorshipPaymentCommand(
    Guid Id, decimal Amount, DateOnly Date, Guid AccountId, string? PaymentMethod, string? Reference, string? Notes) : ICommand<Guid>;

public sealed record GetBeneficiarySponsorshipsQuery(Guid FamilyId) : IQuery<IReadOnlyList<SponsorshipSummary>>;

public sealed record GetSponsorSponsorshipsQuery(Guid SupplierId) : IQuery<IReadOnlyList<SponsorshipSummary>>;

/// <summary>O4: the sponsor's effective settings; <see cref="IsDefault"/> when no row exists (the global default applies).
/// BS-A5: the overpayment policy is removed.</summary>
public sealed record SponsorSettingsItem(Guid SupplierId, int GraceDays, bool IsDefault);

public sealed record GetSponsorSettingsQuery(Guid SupplierId) : IQuery<SponsorSettingsItem>;

/// <summary>RVF-LOW (A10): a null <see cref="GraceDays"/> removes the sponsor's own setting - the global default applies again.</summary>
public sealed record SetSponsorSettingsCommand(Guid SupplierId, int? GraceDays) : ICommand;

/// <summary>
/// BS-A9 (owner decisions D2, D3, D4, D6; replaces BS-A5's cards). Every figure is in the caller's fund scope (or the one
/// fund asked for). The definitions are one place (CLAUDE.md `## BS`, plan §1):
/// <list type="bullet">
/// <item><see cref="PaidOutInRange"/> / <see cref="CollectedInRange"/>: approved expenses to a sponsored beneficiary, and approved
/// sponsorship incomes - each minus its approved reversals, by document date in <see cref="Range"/> (default 1 January of
/// this year → today).</item>
/// <item><see cref="LastMonth"/>: the same two figures for the previous calendar month (D2).</item>
/// <item><see cref="CurrentMonth"/>: installments due this calendar month - required, collected (advance included) and
/// remaining (D3).</item>
/// <item><see cref="LateEarlierMonths"/>: what is still unpaid on late installments due before this month.</item>
/// <item><see cref="Sponsors"/>: the 20 sponsors with the most due (this month's remaining + late earlier), of
/// <see cref="SponsorsTotal"/>; the full list is report R-S2 (D6).</item>
/// </list>
/// </summary>
public sealed record SponsorshipDashboard(
    DateRange Range, decimal PaidOutInRange, decimal CollectedInRange, MonthMoney LastMonth, CurrentMonthFigures CurrentMonth,
    decimal LateEarlierMonths, IReadOnlyList<SponsorDueRow> Sponsors, int SponsorsTotal);

public sealed record DateRange(DateOnly From, DateOnly To);

/// <summary>D2: a past month's money - paid out to sponsored beneficiaries and collected from sponsors.</summary>
public sealed record MonthMoney(DateOnly MonthStart, DateOnly MonthEnd, decimal PaidOut, decimal Collected);

/// <summary>D3: the installments due in the month. <see cref="Sponsorships"/> / <see cref="Sponsors"/> count those with at
/// least one counted installment due in it.</summary>
public sealed record CurrentMonthFigures(
    DateOnly MonthStart, DateOnly MonthEnd, decimal Required, decimal Collected, decimal Remaining, int Sponsorships, int Sponsors);

/// <summary>
/// D6: one sponsor. <see cref="TotalDue"/> = <see cref="RemainingThisMonth"/> + <see cref="LateEarlierMonths"/>.
/// <see cref="Advance"/> is paid ahead on the sponsor's ACTIVE sponsorships' periods that have not started - not the sum of
/// the sponsorship detail screens' <c>Advance</c>, which also counts a cancelled sponsorship's prepaid rows (N2).
/// <see cref="Email"/> is filled by report R-S2 only (omitted on the dashboard).
/// </summary>
public sealed record SponsorDueRow(
    Guid SponsorSupplierId, string SponsorNameAr, string? Phone, int Sponsorships, decimal RequiredThisMonth, decimal PaidThisMonth,
    decimal RemainingThisMonth, decimal LateEarlierMonths, decimal TotalDue, decimal Advance, DateOnly? LastPaymentDate,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Email = null,
    int Model = 1);

/// <summary>BS-A9: <c>From</c> defaults to 1 January of this year and <c>To</c> to today; a range is at most 120 months.</summary>
public sealed record GetSponsorshipDashboardQuery(DateOnly? From, DateOnly? To, Guid? FundId) : IQuery<SponsorshipDashboard>;

/// <summary>FAM-A3 (plan §6): the named family member a sponsorship is for (an orphan, say), as Beneficiaries resolves it
/// now - any status, so an existing sponsorship keeps showing the name. Null = a whole-family sponsorship.</summary>
/// <summary>FAM-A4: one family change that reached this sponsorship (<c>fin.SponsorshipEvents</c>), oldest first.
/// <see cref="Kind"/> is <c>MemberMoved</c> or <c>FamilyMerged</c>; <see cref="Outcome"/> is <c>Applied</c> (the sponsorship
/// moved from <see cref="FromFamilyId"/> to <see cref="ToFamilyId"/>) or <c>Skipped</c> (<see cref="Note"/> says
/// why; From = To).</summary>
public sealed record SponsorshipHistoryItem(
    string Kind, string KindAr, string Outcome, Guid FromFamilyId, string FromNameAr, Guid ToFamilyId, string ToNameAr,
    Guid? BeneficiaryId, string? Note, DateTime AtUtc);

public sealed record SponsorshipMemberRef(Guid Id, string Number, string FullNameAr, string RelationAr, bool IsOrphan);
