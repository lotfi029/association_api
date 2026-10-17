using BuildingBlocks.Messaging;

namespace Finance.Contracts.Sponsorships;

/// <summary>FR-34, the same numbers everywhere (one calculator). <see cref="Credit"/> is «رصيد دائن» (O4/R7) - BS-A5: no credit
/// is written any more; it reports only rows from before (decision 6: history, not shown by the web);
/// <see cref="CollectionRate"/> is Received ÷ DueToDate, a percentage. BS-A5: for an open-ended sponsorship only the periods
/// already started count.</summary>
public sealed record SponsorshipTotals(
    decimal Expected, decimal DueToDate, decimal Received, decimal Pending, decimal Remaining, decimal Overdue, int OverdueCount,
    decimal Credit, decimal CollectionRate);

/// <summary><see cref="State"/> Open/Suspended/Cancelled/Waived (stored); <see cref="PaymentStatus"/> Paid/PartiallyPaid/Unpaid
/// or the stored state (derived).</summary>
public sealed record InstallmentItem(
    Guid Id, int SeqNo, DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly DueDate, decimal ExpectedAmount, decimal PaidAmount,
    string State, string PaymentStatus, bool IsOverdue);

/// <summary>A payment (an income with this sponsorship) and how its money was allocated. BS-A5: the part not allocated to a
/// started period is plain income (Amount − AllocatedToInstallments); <see cref="Credit"/> is only pre-BS-A5 credit.</summary>
public sealed record SponsorshipPaymentItem(
    Guid TransactionId, string Number, DateOnly Date, decimal Amount, string Status, Guid? ReversedByTransactionId,
    decimal AllocatedToInstallments, decimal Credit);

public sealed record SponsorshipSummary(
    Guid Id, string Number, Guid SponsorSupplierId, string SponsorNameAr, Guid BeneficiaryId, string BeneficiaryNameAr, Guid FundId,
    decimal Amount, string Preset, string IntervalUnit, int IntervalCount, DateOnly StartDate, DateOnly? EndDate, string Status,
    SponsorshipTotals Totals, bool IsOpenEnded);

public sealed record SponsorshipDetail(
    Guid Id, string Number, Guid SponsorSupplierId, string SponsorNameAr, Guid BeneficiaryId, string BeneficiaryNameAr,
    Guid FundId, string FundNameAr, Guid CategoryId, string CategoryNameAr, decimal Amount, string Preset, string IntervalUnit, int IntervalCount,
    DateOnly StartDate, DateOnly? EndDate, string Status, string? Purpose, string? Notes, DateOnly? SuspendedFrom, string? CancelReason,
    string? CompleteReason, int GraceDays, SponsorshipTotals Totals,
    IReadOnlyList<InstallmentItem> Installments, IReadOnlyList<SponsorshipPaymentItem> Payments, bool IsOpenEnded);

/// <summary>CSV-1 (A-2). The list's figures over the whole filter, not the page: <see cref="Count"/> sponsorships, the
/// <see cref="Active"/> ones, the sums of each row's <see cref="SponsorshipTotals"/> (one calculator,
/// <c>SponsorshipTotalsCalculator</c>), and <see cref="OverdueCount"/> - the sponsorships with at least one overdue
/// installment (the web tile «N كفالة متأخرة»), not the installments.</summary>
public sealed record SponsorshipListTotals(int Count, int Active, decimal Received, decimal Remaining, decimal Overdue, int OverdueCount);

/// <summary>CSV-1: <see cref="Totals"/> is appended last (additive).</summary>
public sealed record SponsorshipPage(IReadOnlyList<SponsorshipSummary> Items, int TotalCount, int Page, int PageSize, SponsorshipListTotals Totals);

public sealed record GetSponsorshipsQuery(string? Status, Guid? SponsorId, Guid? BeneficiaryId, bool OverdueOnly, int Page, int PageSize)
    : IQuery<SponsorshipPage>;

public sealed record GetSponsorshipQuery(Guid Id) : IQuery<SponsorshipDetail>;

/// <summary><see cref="Preset"/> Weekly / Monthly / Quarterly / SemiAnnual / Yearly / Custom; <see cref="IntervalUnit"/>
/// (Day/Week/Month/Year) and <see cref="IntervalCount"/> (1-366) are read for Custom only. <see cref="FundId"/> defaults to the
/// General fund, <see cref="CategoryId"/> to «كفالات». BS-A5: <see cref="EndDate"/> is optional - none = open-ended.</summary>
public sealed record CreateSponsorshipCommand(
    Guid SponsorSupplierId, Guid BeneficiaryId, Guid? FundId, Guid? CategoryId, decimal Amount, string Preset, string? IntervalUnit,
    int? IntervalCount, DateOnly StartDate, DateOnly? EndDate, string? Purpose, string? Notes) : ICommand<Guid>;

public sealed record UpdateSponsorshipCommand(
    Guid Id, Guid SponsorSupplierId, Guid BeneficiaryId, Guid? FundId, Guid? CategoryId, decimal Amount, string Preset, string? IntervalUnit,
    int? IntervalCount, DateOnly StartDate, DateOnly? EndDate, string? Purpose, string? Notes) : ICommand;

public sealed record ActivateSponsorshipCommand(Guid Id) : ICommand;

/// <summary>A new amount from <see cref="EffectiveDate"/> (unpaid, unstarted installments only). BS-A5: the end date is no
/// longer amended; <see cref="MakeOpenEnded"/> (R4) removes a closed-ended sponsorship's end date - never the reverse.</summary>
public sealed record AmendSponsorshipCommand(Guid Id, decimal Amount, DateOnly EffectiveDate, bool? MakeOpenEnded) : ICommand;

public sealed record SuspendSponsorshipCommand(Guid Id, DateOnly FromDate) : ICommand;

public sealed record ResumeSponsorshipCommand(Guid Id) : ICommand;

public sealed record CancelSponsorshipCommand(Guid Id, string Reason) : ICommand;

/// <summary><see cref="WaiveRemaining"/> must be true when installments are unpaid.</summary>
public sealed record CompleteSponsorshipCommand(Guid Id, string Reason, bool WaiveRemaining) : ICommand;

/// <summary>Records a payment: an Income (PendingApproval) of the sponsorship's fund and category, allocated when approved.</summary>
public sealed record RecordSponsorshipPaymentCommand(
    Guid Id, decimal Amount, DateOnly Date, Guid AccountId, string? PaymentMethod, string? Reference, string? Notes) : ICommand<Guid>;

public sealed record GetBeneficiarySponsorshipsQuery(Guid BeneficiaryId) : IQuery<IReadOnlyList<SponsorshipSummary>>;

public sealed record GetSponsorSponsorshipsQuery(Guid SupplierId) : IQuery<IReadOnlyList<SponsorshipSummary>>;

/// <summary>O4: the sponsor's effective settings; <see cref="IsDefault"/> when no row exists (the global default applies).
/// BS-A5: the overpayment policy is removed.</summary>
public sealed record SponsorSettingsItem(Guid SupplierId, int GraceDays, bool IsDefault);

public sealed record GetSponsorSettingsQuery(Guid SupplierId) : IQuery<SponsorSettingsItem>;

public sealed record SetSponsorSettingsCommand(Guid SupplierId, int GraceDays) : ICommand;

/// <summary>
/// BS-A5 (change #5): the sponsorships dashboard. <see cref="TotalCollected"/> = approved sponsorship payments (incomes with a
/// sponsorship) minus their approved reversals; <see cref="TotalPaidOut"/> = approved expenses whose payee is a beneficiary
/// with at least one non-Draft sponsorship, minus their approved reversals - both by document date in the range (all-time
/// when none is given) and in the caller's fund scope (or the one fund asked for). <see cref="CurrentPeriods"/>: one card per
/// preset present among the Active sponsorships in scope (today, not the range).
/// </summary>
public sealed record SponsorshipDashboard(decimal TotalCollected, decimal TotalPaidOut, IReadOnlyList<SponsorshipPeriodCard> CurrentPeriods);

/// <summary>BS-A5: one preset's "this period". <see cref="Required"/> = Σ expected of the open installments whose period
/// contains today, <see cref="Collected"/> = Σ paid on them, <see cref="Remaining"/> = the difference;
/// <see cref="Sponsorships"/> counts every Active sponsorship of the preset - one in a suspended gap (no such installment)
/// adds 0 to the money (R10). <see cref="PeriodStart"/>/<see cref="PeriodEnd"/> span those installments (each sponsorship
/// keeps its own anchor), null when there is none. <see cref="LabelAr"/>: «هذا الأسبوع» / «هذا الشهر» / «هذا الربع» /
/// «هذا النصف» / «هذه السنة» / «الدورة الحالية» (Custom).</summary>
public sealed record SponsorshipPeriodCard(
    string Preset, string LabelAr, DateOnly? PeriodStart, DateOnly? PeriodEnd, int Sponsorships, decimal Required, decimal Collected, decimal Remaining);

public sealed record GetSponsorshipDashboardQuery(DateOnly? From, DateOnly? To, Guid? FundId) : IQuery<SponsorshipDashboard>;
